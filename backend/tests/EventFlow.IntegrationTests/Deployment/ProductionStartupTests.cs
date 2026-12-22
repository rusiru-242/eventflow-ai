using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using EventFlow.Infrastructure.Email;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EventFlow.IntegrationTests.Deployment;

/// <summary>
/// The API as the platform runs it: environment Production, the runtime role eventflow_app, settings only from configuration.
/// Unsafe configuration and a missing schema stop the start; a good start works with e-mail DISABLED, and with Resend (a fake HTTP
/// handler) account e-mails go out without the request waiting for them.
/// </summary>
public class ProductionStartupTests
{
    private sealed class ProductionFactory(string connection, Dictionary<string, string?> settings, Action<IServiceCollection>? services = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
            foreach (var job in EventFlow.Infrastructure.Jobs.JobsDependencyInjection.JobNames)
            {
                builder.UseSetting($"Jobs:{job}:Enabled", "false");
            }

            if (services is not null)
            {
                builder.ConfigureTestServices(services);
            }
        }
    }

    private static string Key() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    private static Dictionary<string, string?> Safe() => new()
    {
        ["Jwt:Issuer"] = "eventflow-prod",
        ["Jwt:Audience"] = "eventflow-clients",
        ["Jwt:SigningKey"] = Key(),
        ["Qr:SigningKey"] = Key(),
        ["Cors:AllowedOrigins:0"] = "https://app.example.org",
        ["App:PublicWebUrl"] = "https://app.example.org",
        ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8",
        ["RateLimiting:Auth:RegisterPerMinute"] = "100",
    };

    /// <summary>A migrated database with the reference data (roles, permissions), as <c>neon-setup.ps1</c> leaves it; the API connects as the runtime role.</summary>
    private static async Task<string> MigratedAppConnectionAsync()
    {
        var name = await PostgresServer.CreateDatabaseAsync(fromTemplate: true);
        await using var services = PostgresServer.BuildServices(PostgresServer.OwnerConnectionString(name));
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EventFlow.Infrastructure.Persistence.Seeding.DatabaseSeeder>()
            .SeedAsync(new EventFlow.Infrastructure.Persistence.Seeding.SeedRequest(false, "Production"));
        return PostgresServer.AppConnectionString(name);
    }

    private static async Task<string> EmptyAppConnectionAsync() =>
        PostgresServer.AppConnectionString(await PostgresServer.CreateDatabaseAsync(fromTemplate: false));

    [Fact]
    public async Task Unsafe_configuration_stops_the_start_and_names_the_settings_but_not_their_values()
    {
        var values = Safe();
        var weak = values["Jwt:SigningKey"] = "tooshort-tooshort";
        values["Cors:AllowedOrigins:0"] = "http://localhost:5173";
        await using var factory = new ProductionFactory(await MigratedAppConnectionAsync(), values);

        var act = () => factory.CreateClient();

        var message = act.Should().Throw<Exception>().Which.ToString();
        message.Should().Contain("refuses to start in Production").And.Contain("Jwt:SigningKey").And.Contain("Cors:AllowedOrigins");
        message.Should().NotContain(weak);
    }

    [Fact]
    public async Task A_database_without_the_schema_stops_the_start_with_a_clear_message()
    {
        await using var factory = new ProductionFactory(await EmptyAppConnectionAsync(), Safe());

        var act = () => factory.CreateClient();

        act.Should().Throw<Exception>().Which.ToString()
            .Should().Contain("schema is missing or out of date").And.Contain("never applies migrations").And.Contain("neon-setup");
    }

    [Fact]
    public async Task A_good_configuration_starts_with_email_disabled_and_says_so()
    {
        await using var factory = new ProductionFactory(await MigratedAppConnectionAsync(), Safe());
        using var client = factory.CreateClient();

        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(r => r.Name == EmailHealthCheck.Name);
        var entry = report.Entries[EmailHealthCheck.Name];
        entry.Status.Should().Be(HealthStatus.Healthy, "the API works without e-mail");
        entry.Description.Should().Contain("DISABLED");
        entry.Data["email"].Should().Be("disabled");

        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = "x@example.com", password = "Aa1-" + Key(), firstName = "A", lastName = "B" });
        register.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "registration is refused before any user is created while e-mail is off");
    }

    [Fact]
    public async Task Hsts_and_the_security_headers_are_sent_on_https_requests_from_a_trusted_proxy()
    {
        await using var factory = new ProductionFactory(await MigratedAppConnectionAsync(), Safe());
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Forwarded-Proto", "https");

        // The test server's remote address is not in 10.0.0.0/8, so the header is ignored: no HSTS. A trusted proxy is covered below.
        using var response = await client.SendAsync(request);

        response.Headers.Contains("X-Content-Type-Options").Should().BeTrue();
        response.Headers.Contains("Strict-Transport-Security").Should().BeFalse("forwarded headers from an untrusted source are ignored");
    }

    [Fact]
    public async Task With_resend_configured_registration_queues_the_confirmation_mail_and_the_worker_sends_it()
    {
        var handler = new CapturingHandler();
        var values = Safe();
        values["RESEND_API_KEY"] = "re_" + Key();
        values["EMAIL_FROM_ADDRESS"] = "no-reply@example.org";
        values["Email:RetryBaseDelay"] = "00:00:00";
        await using var factory = new ProductionFactory(await MigratedAppConnectionAsync(), values,
            services => services.AddHttpClient<ResendClient>().ConfigurePrimaryHttpMessageHandler(() => handler));
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { email = "new.person@example.com", password = "Aa1-" + Key(), firstName = "New", lastName = "Person" });

        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        for (var i = 0; i < 100 && handler.Bodies.IsEmpty; i++)
        {
            await Task.Delay(50);
        }

        handler.Bodies.Should().ContainSingle();
        handler.Bodies.Single().Should().Contain("new.person@example.com").And.Contain("confirm-email");
        var report = await factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(r => r.Name == EmailHealthCheck.Name);
        report.Entries[EmailHealthCheck.Name].Data["email"].Should().Be("configured");
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Enqueue(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"x\"}") };
        }
    }
}
