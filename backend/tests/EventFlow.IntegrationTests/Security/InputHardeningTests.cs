using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Security;

/// <summary>
/// Hostile input: SQL-injection probes in every string query parameter of every GET operation (taken from the committed OpenAPI
/// document), mass assignment, malformed and oversized bodies. None may reach a 5xx, leak a database error, or change data it should not.
/// </summary>
public partial class InputHardeningTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static readonly string[] Probes =
    [
        "' OR '1'='1", "'; DROP TABLE events; --", "\" OR \"\"=\"", "1; SELECT pg_sleep(5)--", "%' UNION SELECT NULL,NULL--",
        "\\'; --", "\0", "{\"$ne\":null}", "${jndi:ldap://x}", "../../etc/passwd", "<script>alert(1)</script>",
    ];

    // The SQLSTATE codes are matched only as whole tokens: every ProblemDetails body carries a traceId made of 32 hex digits, which by
    // chance contains "42601" or "42703" now and then (about 1 run in 10 over this many requests), so a bare substring test is flaky.
    [GeneratedRegex(@"(?<![0-9a-fA-F])(42601|42703)(?![0-9a-fA-F])")]
    private static partial Regex SqlState();

    private static readonly string[] LeakMarkers = ["npgsql", "syntax error", "stack trace", "   at EventFlow."];

    /// <summary>The first database or stack marker found in a response body, or null.</summary>
    internal static string? FindLeak(string body) =>
        LeakMarkers.FirstOrDefault(m => body.Contains(m, StringComparison.OrdinalIgnoreCase))
        ?? (SqlState().Match(body) is { Success: true } state ? state.Value : null);

    private readonly EventKit kit = new(fixture);

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex PathParameter();

    private static string Iso(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static IEnumerable<(string Path, string[] StringParameters)> GetOperationsWithStringParameters()
    {
        var document = JsonNode.Parse(File.ReadAllText(OpenApiDocumentTests.CommittedPath))!;
        foreach (var (path, item) in document["paths"]!.AsObject())
        {
            var get = item!["get"];
            if (get is null)
            {
                continue;
            }

            var names = (get["parameters"]?.AsArray() ?? [])
                .Where(p => p!["in"]!.GetValue<string>() == "query" && p["schema"]?["type"]?.GetValue<string>() == "string")
                .Select(p => p!["name"]!.GetValue<string>())
                .ToArray();
            if (names.Length > 0)
            {
                yield return (path, names);
            }
        }
    }

    [Fact]
    public async Task Hostile_text_in_any_string_query_parameter_of_any_GET_is_answered_without_a_server_error_or_database_detail()
    {
        var admin = await kit.TokenAsync(EventKit.Admin);
        var operations = GetOperationsWithStringParameters().ToList();
        operations.Should().NotBeEmpty("the openapi document declares string filters");
        var failures = new List<string>();
        foreach (var (path, names) in operations)
        {
            var url = PathParameter().Replace(path, Guid.Empty.ToString());
            foreach (var name in names)
            {
                foreach (var probe in Probes)
                {
                    using var response = await AuthApi.GetAsync(kit.Client, $"{url}?{name}={Uri.EscapeDataString(probe)}", admin);
                    var body = await response.Content.ReadAsStringAsync();
                    if ((int)response.StatusCode >= 500)
                    {
                        failures.Add($"{path}?{name}= {probe} -> {(int)response.StatusCode}");
                    }
                    else if (FindLeak(body) is { } marker)
                    {
                        // Say what matched, where, and a short excerpt around it (response bodies of error answers carry no secrets).
                        var at = body.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                        var excerpt = body.Substring(Math.Max(0, at - 80), Math.Min(body.Length - Math.Max(0, at - 80), 240)).ReplaceLineEndings(" ");
                        failures.Add($"{path}?{name}= {probe} -> {(int)response.StatusCode} {response.Content.Headers.ContentType} leaks database or stack detail: marker '{marker}' in: …{excerpt}…");
                    }
                }
            }
        }

        failures.Should().BeEmpty();

        // The probes were data, not code: the tables they name still answer.
        (await AuthApi.GetAsync(kit.Client, "/api/v1/events?pageSize=1", admin)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("{\"traceId\":\"00-a8442601c0d1e2f3a4b5c6d7e8f90123-1111222233334444-00\"}")]
    [InlineData("{\"traceId\":\"00-0123456789abcdef0123456789142703-1111222233334444-00\"}")]
    public void A_trace_id_that_happens_to_contain_a_sqlstate_number_is_not_a_leak(string body) => FindLeak(body).Should().BeNull();

    [Theory]
    [InlineData("Npgsql.PostgresException: 42601: syntax error at or near", "Npgsql")]
    [InlineData("SqlState: 42703", "42703")]
    [InlineData("code 42601.", "42601")]
    [InlineData("   at EventFlow.Infrastructure.Foo()", "   at EventFlow.")]
    public void Real_database_and_stack_detail_is_still_a_leak(string body, string marker) =>
        FindLeak(body).Should().BeEquivalentTo(marker);

    [Fact]
    public async Task Health_and_system_health_answers_carry_no_configuration()
    {
        var admin = await kit.TokenAsync(EventKit.Admin);
        foreach (var path in new[] { "/health/live", "/health/ready", "/api/v1/ping", "/api/v1/admin/system-health" })
        {
            using var response = await AuthApi.GetAsync(kit.Client, path + "?probe=" + Uri.EscapeDataString("' OR '1'='1"), admin);
            var body = await response.Content.ReadAsStringAsync();
            ((int)response.StatusCode).Should().BeLessThan(500, path);
            FindLeak(body).Should().BeNull(path);
            foreach (var secretLike in new[] { "Password=", "Username=", "Host=", "SigningKey", "ConnectionString", "re_", "Bearer " })
            {
                body.Should().NotContain(secretLike, $"{path} must not describe configuration");
            }
        }
    }

    [Fact]
    public async Task Sort_values_outside_the_allow_list_are_refused_not_spliced_into_a_query()
    {
        var admin = await kit.TokenAsync(EventKit.Admin);
        foreach (var sort in new[] { "title; DROP TABLE events", "(select 1)", "password_hash", "\"title\"" })
        {
            using var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/events?sort={Uri.EscapeDataString(sort)}", admin);
            ((int)response.StatusCode).Should().BeInRange(400, 499, $"sort={sort}");
        }
    }

    [Fact]
    public async Task Fields_the_caller_may_not_set_are_ignored_when_creating_an_event()
    {
        var organizer = await kit.NewOrganizerAsync();
        var other = await kit.NewOrganizerAsync();
        var start = DateTime.UtcNow.AddDays(500);
        var body = new JsonObject
        {
            ["title"] = $"Mass assignment {Guid.NewGuid():N}",
            ["description"] = "x",
            ["categoryId"] = (await kit.CategoryIdAsync()).ToString(),
            ["timeZone"] = "Asia/Colombo",
            ["expectedAttendance"] = 10,
            ["visibility"] = "Public",
            ["startsAt"] = Iso(start),
            ["endsAt"] = Iso(start.AddHours(2)),
            ["status"] = "Published",
            ["organizerId"] = other.Id.ToString(),
            ["createdBy"] = other.Id.ToString(),
            ["id"] = "00000000-0000-0000-0000-000000000001",
            ["isDeleted"] = true,
        };
        using var response = await AuthApi.PostAsync(kit.Client, "/api/v1/events", body, organizer.Token);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var created = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        created["status"]!.GetValue<string>().Should().Be("Draft");
        created["id"]!.GetValue<string>().Should().NotBe("00000000-0000-0000-0000-000000000001");
        if (created["organizerId"] is { } organizerId)
        {
            organizerId.GetValue<string>().Should().Be(organizer.Id.ToString());
        }

        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{created["id"]}", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Registering_with_role_fields_does_not_grant_a_role()
    {
        var email = $"mass-{Guid.NewGuid():N}@example.test";
        using var register = await AuthApi.PostAsync(kit.Client, "/api/v1/auth/register", new JsonObject
        {
            ["email"] = email, ["password"] = "Pw1!" + Guid.NewGuid().ToString("N")[..12], ["firstName"] = "A", ["lastName"] = "B",
            ["timeZone"] = "Asia/Colombo", ["roles"] = new JsonArray("Admin"), ["role"] = "Admin", ["emailConfirmed"] = true, ["isAdmin"] = true,
        });
        register.IsSuccessStatusCode.Should().BeTrue();
        fixture.Emails.Sent.Should().Contain(s => s.Email == email && s.Kind == CapturingEmailSender.Confirmation,
            "the account still needs its confirmation e-mail: emailConfirmed was ignored");
    }

    [Fact]
    public async Task Profile_update_cannot_change_the_email_or_roles()
    {
        var user = await kit.NewUserAsync("profile");
        using var response = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, "/api/v1/me/profile", new JsonObject
        {
            ["firstName"] = "New", ["lastName"] = "Name", ["timeZone"] = "Asia/Colombo",
            ["email"] = "attacker@example.test", ["roles"] = new JsonArray("Admin"),
        }, user.Token);
        ((int)response.StatusCode).Should().BeLessThan(500);
        var me = await AuthApi.MeAsync(kit.Client, user.Token);
        me.Email.Should().Be(user.Email);
        me.Roles.Should().NotContain("Admin");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"just a string\"")]
    [InlineData("{\"email\": {\"$gt\": \"\"}, \"password\": [1,2,3]}")]
    public async Task Malformed_json_bodies_are_a_4xx_never_a_500(string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        using var response = await kit.Client.SendAsync(request);
        ((int)response.StatusCode).Should().BeInRange(400, 499);
    }

    [Fact]
    public async Task A_wrong_content_type_is_refused()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = new StringContent("email=a&password=b", Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        using var response = await kit.Client.SendAsync(request);
        ((int)response.StatusCode).Should().BeInRange(400, 499);
    }

    [Fact]
    public async Task A_huge_field_is_refused_by_validation_not_stored()
    {
        var organizer = await kit.NewOrganizerAsync();
        var start = DateTime.UtcNow.AddDays(520);
        using var response = await AuthApi.PostAsync(kit.Client, "/api/v1/events", new
        {
            title = new string('A', 900_000), description = "x", categoryId = await kit.CategoryIdAsync(), timeZone = "Asia/Colombo",
            expectedAttendance = 10, visibility = "Public", startsAt = Iso(start), endsAt = Iso(start.AddHours(2)),
        }, organizer.Token);
        ((int)response.StatusCode).Should().BeInRange(400, 499);
    }

    [Fact]
    public async Task A_NUL_character_in_a_json_text_field_is_not_a_server_error()
    {
        var organizer = await kit.NewOrganizerAsync();
        var start = DateTime.UtcNow.AddDays(530);
        using var response = await AuthApi.PostAsync(kit.Client, "/api/v1/events", new
        {
            title = "before\0after", description = "x\0", categoryId = await kit.CategoryIdAsync(), timeZone = "Asia/Colombo",
            expectedAttendance = 10, visibility = "Public", startsAt = Iso(start), endsAt = Iso(start.AddHours(2)),
        }, organizer.Token);
        ((int)response.StatusCode).Should().BeInRange(200, 499, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void The_server_limits_request_bodies_and_headers_and_hides_its_name()
    {
        // TestServer does not run Kestrel, so the limits are asserted on the configured options the real host starts with.
        var options = fixture.Factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;
        options.Limits.MaxRequestBodySize.Should().BeLessThanOrEqualTo(1024 * 1024);
        options.Limits.MaxRequestHeadersTotalSize.Should().BeLessThanOrEqualTo(32 * 1024);
        options.AddServerHeader.Should().BeFalse();
    }

    [Fact]
    public async Task Errors_do_not_name_the_server_or_expose_stack_traces()
    {
        using var response = await kit.Client.GetAsync(new Uri("/api/v1/events/not-a-guid", UriKind.Relative));
        response.Headers.Contains("Server").Should().BeFalse();
        var body = await response.Content.ReadAsStringAsync();
        LeakMarkers.Should().NotContain(m => body.Contains(m, StringComparison.OrdinalIgnoreCase));
    }
}
