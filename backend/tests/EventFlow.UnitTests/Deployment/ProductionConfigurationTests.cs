using System.Security.Cryptography;
using EventFlow.Api.Configuration;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;

namespace EventFlow.UnitTests.Deployment;

public class ProductionConfigurationTests
{
    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "EventFlow.Api";

        public string ContentRootPath { get; set; } = "/";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static string Key() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    /// <summary>A complete, safe Production configuration (every value is generated here or obviously fake).</summary>
    private static Dictionary<string, string?> Safe() => new()
    {
        ["ConnectionStrings:DefaultConnection"] = "Host=db.example.org;Database=eventflow;Username=eventflow_app;Password=" + Key(),
        ["Jwt:Issuer"] = "eventflow-prod",
        ["Jwt:Audience"] = "eventflow-web-and-mobile",
        ["Jwt:SigningKey"] = Key(),
        ["Qr:SigningKey"] = Key(),
        ["Cors:AllowedOrigins:0"] = "https://app.example.org",
        ["App:PublicWebUrl"] = "https://app.example.org",
        ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8",
    };

    private static IReadOnlyList<string> Check(Dictionary<string, string?> values) =>
        ProductionConfiguration.Problems(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    [Fact]
    public void A_complete_safe_configuration_has_no_problems()
    {
        Check(Safe()).Should().BeEmpty();
    }

    [Fact]
    public void The_rule_based_launch_needs_no_ai_service_settings()
    {
        var values = Safe();
        values["AiService:BaseUrl"] = "";

        Check(values).Should().BeEmpty();
    }

    public static TheoryData<string, string?, string> Unsafe() => new()
    {
        { "ConnectionStrings:DefaultConnection", "", "ConnectionStrings__DefaultConnection" },
        { "Jwt:SigningKey", "", "Jwt:SigningKey" },
        { "Jwt:SigningKey", "short", "too short" },
        { "Jwt:SigningKey", "this-is-a-placeholder-key-please-change-me-0123456789", "placeholder" },
        { "Jwt:SigningKey", new string('a', 64), "placeholder" },
        { "Jwt:Issuer", "eventflow-api-docker", "Jwt:Issuer" },
        { "Jwt:Audience", "eventflow-clients-docker", "Jwt:Audience" },
        { "Jwt:Issuer", "", "Jwt:Issuer" },
        { "Qr:SigningKey", "", "Qr:SigningKey" },
        { "Qr:SigningKey", "short", "Qr:SigningKey" },
        { "Cors:AllowedOrigins:0", "http://localhost:5173", "Cors:AllowedOrigins" },
        { "Cors:AllowedOrigins:0", "http://app.example.org", "Cors:AllowedOrigins" },
        { "Cors:AllowedOrigins:0", "https://127.0.0.1", "Cors:AllowedOrigins" },
        { "App:PublicWebUrl", "http://localhost:5173", "App:PublicWebUrl" },
        { "App:PublicWebUrl", "", "App:PublicWebUrl" },
        { "Swagger:Enabled", "true", "Swagger" },
        { "Seed:Demo", "true", "Seed:Demo" },
        { "Seed:DemoUserPassword", "x", "Seed:Demo" },
        { "Auth:RefreshCookie:SameSite", "Sometimes", "SameSite" },
        { "Auth:RefreshCookie:Domain", "https://example.org", "Domain" },
        { "Email:ApiKey", "re_only_a_key", "Email" },
    };

    [Theory]
    [MemberData(nameof(Unsafe))]
    public void An_unsafe_or_missing_setting_is_reported_by_name(string key, string? value, string expected)
    {
        var values = Safe();
        values[key] = value;

        var problems = Check(values);

        problems.Should().Contain(p => p.Contains(expected, StringComparison.OrdinalIgnoreCase), $"setting {key} = '{value}' must be refused");
    }

    [Fact]
    public void Several_problems_are_reported_together_and_no_value_is_printed()
    {
        var values = Safe();
        var secret = values["Jwt:SigningKey"] = "hunter2-hunter2-hunter2-hunter2-hunter2-xx";
        values["Qr:SigningKey"] = secret;
        values["ConnectionStrings:DefaultConnection"] = "";
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var environment = new FakeEnvironment("Production");

        var act = () => ProductionConfiguration.ThrowIfUnsafe(config, environment);

        var message = act.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("ConnectionStrings__DefaultConnection").And.Contain("must differ from Jwt:SigningKey");
        message.Should().NotContain("hunter2");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Docker")]
    [InlineData("Testing")]
    public void Only_Production_is_checked(string environmentName)
    {
        var environment = new FakeEnvironment(environmentName);

        var act = () => ProductionConfiguration.ThrowIfUnsafe(new ConfigurationBuilder().Build(), environment);

        act.Should().NotThrow();
    }

    [Fact]
    public void The_ai_service_needs_a_strong_distinct_secret_once_it_is_switched_on()
    {
        var values = Safe();
        values["AiService:BaseUrl"] = "http://eventflow-ai:10000";
        Check(values).Should().Contain(p => p.Contains("AiService:SharedSecret", StringComparison.Ordinal));

        values["AiService:SharedSecret"] = values["Jwt:SigningKey"];
        Check(values).Should().Contain(p => p.Contains("must differ", StringComparison.Ordinal));

        values["AiService:SharedSecret"] = Key();
        Check(values).Should().BeEmpty();
    }

    [Fact]
    public void Forwarded_headers_need_a_trusted_network_or_an_explicit_opt_out()
    {
        var values = Safe();
        values.Remove("ForwardedHeaders:KnownNetworks:0");
        Check(values).Should().Contain(p => p.Contains("ForwardedHeaders", StringComparison.Ordinal));

        values["ForwardedHeaders:KnownProxies"] = "10.1.2.3,10.1.2.4"; // the comma form works too
        Check(values).Should().BeEmpty();

        values.Remove("ForwardedHeaders:KnownProxies");
        values[ProductionConfiguration.OpenEverythingFlag] = "true";
        Check(values).Should().BeEmpty();
    }

    [Fact]
    public void A_complete_resend_configuration_and_the_short_environment_names_are_accepted()
    {
        var values = Safe();
        values["RESEND_API_KEY"] = "re_" + Key();
        values["EMAIL_FROM_ADDRESS"] = "no-reply@example.org";

        Check(values).Should().BeEmpty();
    }
}
