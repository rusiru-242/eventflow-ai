using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Admin;

/// <summary>Phase 11 Part A: overview, system health, staff accounts, role guard, audit logs, settings, contact messages.</summary>
public class AdminScreenTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit events = new(fixture);

    private HttpClient Client => events.Client;

    private Task<string> AdminAsync() => events.TokenAsync(EventKit.Admin);

    private async Task<JsonNode> GetAsync(string url, string token)
    {
        var response = await AuthApi.GetAsync(Client, url, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    [Fact]
    public async Task The_overview_contains_only_the_sections_the_caller_may_see()
    {
        var admin = await GetAsync("/api/v1/admin/overview", await AdminAsync());
        foreach (var section in new[] { "usersByRole", "eventsByStatus", "pendingApprovals", "holdsExpiring", "activeShortages", "outbox", "recentActivity" })
        {
            admin[section].Should().NotBeNull(section);
        }

        var approver = await GetAsync("/api/v1/admin/overview", await events.TokenAsync(EventKit.Approver));
        approver["usersByRole"].Should().BeNull();
        approver["outbox"].Should().BeNull();
        approver["recentActivity"].Should().BeNull();
        approver["pendingApprovals"].Should().NotBeNull();

        var resources = await GetAsync("/api/v1/admin/overview", await events.TokenAsync(EventKit.ResourceManager));
        resources["pendingApprovals"].Should().BeNull();
        resources["eventsByStatus"].Should().BeNull();
        resources["holdsExpiring"]!["equipment"].Should().NotBeNull();
        resources["holdsExpiring"]!["venue"].Should().BeNull();

        (await AuthApi.GetAsync(Client, "/api/v1/admin/overview", await events.TokenAsync(EventKit.Attendee)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task System_health_lists_every_job_and_reveals_no_connection_details()
    {
        var response = await AuthApi.GetAsync(Client, "/api/v1/admin/system-health", await AdminAsync());
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);

        var body = JsonNode.Parse(text)!;
        body["databaseHealthy"]!.GetValue<bool>().Should().BeTrue();
        body["jobs"]!.AsArray().Should().HaveCount(7).And.OnlyContain(j => !j!["enabled"]!.GetValue<bool>(), "tests disable jobs");
        text.Should().NotContainAny("Host=", "Password", "Username=", "SigningKey");
    }

    [Fact]
    public async Task A_staff_account_has_no_password_until_the_person_confirms_and_chooses_one()
    {
        var admin = await AdminAsync();
        var email = $"staff-{Guid.NewGuid():N}@eventflow.test";
        var body = new { email, firstName = "Nimal", lastName = "Silva", roles = new[] { "EventApprover" } };

        var created = await AuthApi.PostAsync(Client, "/api/v1/users", body, admin);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var user = await EventKit.JsonAsync(created);
        user["emailConfirmed"]!.GetValue<bool>().Should().BeFalse();
        user["roles"]!.AsArray().Select(r => r!.GetValue<string>()).Should().Equal("EventApprover");
        var id = user["id"]!.GetValue<Guid>();
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM users WHERE id = '{id}' AND password_hash IS NULL")).Should().Be(1);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'user.created_by_admin' AND entity_id = '{id}'")).Should().Be(1);

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(Client, "/api/v1/users", body, admin), HttpStatusCode.Conflict, "email-taken");
        (await AuthApi.PostAsync(Client, "/api/v1/users", new { email = "x@eventflow.test", firstName = "A", lastName = "B", roles = new[] { "Nope" } }, admin))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.PostAsync(Client, "/api/v1/users", new { email = "y@eventflow.test", firstName = "A", lastName = "B", roles = Array.Empty<string>() }, admin))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Users_filter_by_role_and_lock_state()
    {
        var admin = await AdminAsync();
        var approvers = await GetAsync("/api/v1/users?role=EventApprover&pageSize=100", admin);
        approvers["items"]!.AsArray().Should().NotBeEmpty()
            .And.OnlyContain(u => u!["roles"]!.AsArray().Any(r => r!.GetValue<string>() == "EventApprover"));

        var user = await events.NewUserAsync("locked");
        (await AuthApi.PostAsync(Client, $"/api/v1/users/{user.Id}/lock", accessToken: admin)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var locked = await GetAsync("/api/v1/users?locked=true&pageSize=100", admin);
        locked["items"]!.AsArray().Select(u => u!["id"]!.GetValue<Guid>()).Should().Contain(user.Id);
        var open = await GetAsync($"/api/v1/users?locked=false&search={user.Email}", admin);
        open["totalCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task The_administrator_role_cannot_lose_permissions_and_other_changes_need_a_reason()
    {
        var admin = await AdminAsync();
        var roles = await EventKit.JsonAsync(await AuthApi.GetAsync(Client, "/api/v1/roles", admin));
        Guid RoleId(string name) => roles.AsArray().Single(r => r!["name"]!.GetValue<string>() == name)!["id"]!.GetValue<Guid>();
        var adminRole = RoleId("SystemAdministrator");
        var all = (await GetAsync($"/api/v1/roles/{adminRole}/permissions", admin))["permissions"]!.AsArray()
            .Select(p => p!.GetValue<string>()).ToList();

        var reduced = await AuthApi.SendAsync(Client, HttpMethod.Put, $"/api/v1/roles/{adminRole}/permissions",
            new { permissions = all.Where(p => p != "audit.read").ToArray(), reason = "less" }, admin);
        reduced.StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await AuthApi.SendAsync(Client, HttpMethod.Put, $"/api/v1/roles/{RoleId("Attendee")}/permissions",
            new { permissions = new[] { "registrations.create" } }, admin)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no reason");
    }

    [Fact]
    public async Task Audit_logs_are_filtered_read_and_exported_within_the_range_limit()
    {
        var admin = await AdminAsync();
        var user = await events.NewUserAsync("audited");
        (await AuthApi.PostAsync(Client, $"/api/v1/users/{user.Id}/lock", accessToken: admin)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var page = await GetAsync($"/api/v1/audit-logs?action=user.locked&entityType=User&entityId={user.Id}", admin);
        page["totalCount"]!.GetValue<int>().Should().Be(1);
        var entry = page["items"]![0]!;
        entry["actorName"]!.GetValue<string>().Should().NotBeEmpty();
        var detail = await GetAsync($"/api/v1/audit-logs/{entry["id"]}", admin);
        detail["changes"].Should().NotBeNull();
        detail["correlationId"]!.GetValue<string>().Should().NotBeEmpty();

        var from = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        var to = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        var export = await AuthApi.GetAsync(Client, $"/api/v1/audit-logs/export?from={from}&to={to}", admin);
        export.StatusCode.Should().Be(HttpStatusCode.OK, await export.Content.ReadAsStringAsync());
        export.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csv = await export.Content.ReadAsStringAsync();
        csv.Should().Contain("user.locked").And.Contain(user.Id.ToString());
        var hashes = await fixture.Database.ScalarAsync<string>("SELECT password_hash FROM users WHERE password_hash IS NOT NULL LIMIT 1");
        var stamp = await fixture.Database.ScalarAsync<string>($"SELECT security_stamp FROM users WHERE id = '{user.Id}'");
        csv.Should().NotContain(hashes!).And.NotContain(stamp!);
        (await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM audit_logs WHERE action = 'audit.exported'")).Should().BeGreaterThan(0);

        (await AuthApi.GetAsync(Client, "/api/v1/audit-logs/export", admin)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(Client, $"/api/v1/audit-logs/export?from=2026-01-01T00:00:00Z&to={to}", admin))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "more than 31 days");
    }

    [Fact]
    public async Task Settings_are_validated_stored_and_audited_and_the_currency_is_read_only()
    {
        var admin = await AdminAsync();
        async Task<HttpResponseMessage> PutAsync(string key, object value)
        {
            var etag = (await AuthApi.GetAsync(Client, "/api/v1/settings", admin)).Headers.ETag!.Tag;
            return await events.SendWithIfMatchAsync(HttpMethod.Put, "/api/v1/settings", new { changes = new[] { new { key, value } } }, admin, etag);
        }

        foreach (var (key, value) in new (string, object)[]
                 {
                     ("approvals.reminder_hours", 0), ("approvals.reminder_hours", "12"), ("contact.email", "not an address"),
                     ("platform.name", "x"), ("notifications.email_enabled", "yes"), ("currency.default", "USD"), ("jwt.key", "x"),
                 })
        {
            (await PutAsync(key, value)).StatusCode.Should().Be(HttpStatusCode.BadRequest, $"{key} = {value}");
        }

        (await PutAsync("approvals.reminder_hours", 12)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutAsync("approvals.reminder_hours", 12)).StatusCode.Should().Be(HttpStatusCode.OK, "no change");

        var list = await GetAsync("/api/v1/settings", admin);
        JsonNode Setting(string key) => list.AsArray().Single(s => s!["key"]!.GetValue<string>() == key)!;
        Setting("approvals.reminder_hours")["value"]!.GetValue<int>().Should().Be(12);
        Setting("currency.default")["readOnly"]!.GetValue<bool>().Should().BeTrue();
        (await fixture.Database.ScalarAsync<string>("SELECT changes::text FROM audit_logs WHERE action = 'settings.updated'"))
            .Should().Contain("\"before\": 24").And.Contain("\"after\": 12");
        (await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM audit_logs WHERE action = 'settings.updated'")).Should().Be(1);
    }

    [Fact]
    public async Task Settings_need_the_etag_of_the_last_read_and_a_stale_save_is_refused()
    {
        var admin = await AdminAsync();
        var body = new { changes = new[] { new { key = "platform.name", value = (object)"Concurrent Events" } } };
        var first = await AuthApi.GetAsync(Client, "/api/v1/settings", admin);
        var seen = first.Headers.ETag!.Tag;

        (await events.SendWithIfMatchAsync(HttpMethod.Put, "/api/v1/settings", body, admin, null)).StatusCode
            .Should().Be(HttpStatusCode.PreconditionRequired);
        (await events.SendWithIfMatchAsync(HttpMethod.Put, "/api/v1/settings", body, admin, "W/\"1\"")).StatusCode
            .Should().Be(HttpStatusCode.PreconditionFailed);

        var saved = await events.SendWithIfMatchAsync(HttpMethod.Put, "/api/v1/settings", body, admin, seen);
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        saved.Headers.ETag!.Tag.Should().NotBe(seen, "the page has a new version after a change");

        // A second editor still holding the old page loses cleanly, and nothing is overwritten.
        var stale = new { changes = new[] { new { key = "platform.name", value = (object)"Overwritten" } } };
        await EventKit.ShouldBeProblemAsync(await events.SendWithIfMatchAsync(HttpMethod.Put, "/api/v1/settings", stale, admin, seen),
            HttpStatusCode.PreconditionFailed, "precondition-failed");
        var list = await GetAsync("/api/v1/settings", admin);
        list.AsArray().Single(x => x!["key"]!.GetValue<string>() == "platform.name")!["value"]!.GetValue<string>().Should().Be("Concurrent Events");
    }

    [Fact]
    public async Task Contact_messages_are_listed_and_handled_once()
    {
        (await AuthApi.PostAsync(Client, "/api/v1/contact",
            new { name = "Kamal", email = "kamal@example.com", subject = "Hall hire", message = "Is the hall free?", website = "" }))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        var admin = await AdminAsync();

        var open = await GetAsync("/api/v1/contact-messages?handled=false", admin);
        var id = open["items"]![0]!["id"]!.GetValue<Guid>();
        var handled = await EventKit.JsonAsync(await AuthApi.PostAsync(Client, $"/api/v1/contact-messages/{id}/handle", new { }, admin));
        var at = handled["handledAt"]!.GetValue<string>();
        handled["handledByName"]!.GetValue<string>().Should().NotBeEmpty();
        var again = await EventKit.JsonAsync(await AuthApi.PostAsync(Client, $"/api/v1/contact-messages/{id}/handle", new { }, admin));
        again["handledAt"]!.GetValue<string>().Should().Be(at);
        (await GetAsync("/api/v1/contact-messages?handled=false", admin))["totalCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task The_audit_export_is_rate_limited()
    {
        await using var limited = fixture.CreateFactory(s => s["RateLimiting:AuditExportsPerMinute"] = "1");
        var client = fixture.Client(limited);
        var admin = (await AuthApi.LoginAsync(client, EventKit.Admin, fixture.DemoPassword)).AccessToken;
        const string url = "/api/v1/audit-logs/export?from=2027-01-01T00:00:00Z&to=2027-01-02T00:00:00Z";

        (await AuthApi.GetAsync(client, url, admin)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.GetAsync(client, url, admin)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Staff_see_every_event_and_budget()
    {
        var approver = await events.TokenAsync(EventKit.Approver);
        var list = await GetAsync("/api/v1/events?pageSize=100", approver);
        list["items"].Should().NotBeNull();
        (await GetAsync("/api/v1/budgets?overLimit=false", approver))["items"].Should().NotBeNull();
        (await AuthApi.GetAsync(Client, "/api/v1/events", await events.TokenAsync(EventKit.Organizer)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
