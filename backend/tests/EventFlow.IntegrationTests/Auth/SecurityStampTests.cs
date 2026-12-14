using System.Net;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>A role change outdates existing access tokens and ends the user's sessions.</summary>
public class SecurityStampTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Fact]
    public async Task Role_change_rejects_old_access_tokens_within_the_staleness_window_and_revokes_refresh_tokens()
    {
        var client = fixture.Client();
        var (email, password) = await fixture.CreateConfirmedUserAsync(client, "stamp");
        var admin = await AuthApi.LoginAsync(client, "admin@eventflow.test", fixture.DemoPassword);
        var user = await AuthApi.LoginAsync(client, email, password);
        var me = await AuthApi.MeAsync(client, user.AccessToken);
        var stampBefore = await fixture.Database.ScalarAsync<string>($"SELECT security_stamp FROM users WHERE id = '{me.Id}'");

        // A second API instance (same signing key) with a 2-second stamp cache: it only learns about the change
        // when its cache entry expires. That is the staleness window (at most 60 s in production).
        await using var other = fixture.CreateFactory(s =>
        {
            s["Jwt:SigningKey"] = fixture.Factory.SigningKey;
            s["Jwt:SecurityStampCacheSeconds"] = "2";
        });
        // The window is measured on a clock the test controls, so a slow machine cannot expire it early.
        var clock = new ManualTimeProvider();
        var configure = other.ConfigureServices!;
        other.ConfigureServices = services =>
        {
            configure(services);
            services.AddSingleton<TimeProvider>(clock);
        };
        var otherClient = fixture.Client(other);
        (await AuthApi.GetAsync(otherClient, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await AuthApi.SendAsync(client, HttpMethod.Put, $"/api/v1/users/{me.Id}/roles",
            new { roles = new[] { "Attendee", "EventOrganizer" } }, admin.AccessToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await fixture.Database.ScalarAsync<string>($"SELECT security_stamp FROM users WHERE id = '{me.Id}'"))
            .Should().NotBe(stampBefore);

        // The instance that made the change rejects the old token at once.
        (await AuthApi.GetAsync(client, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The other instance still has the old stamp cached, then rejects the token once the window has passed.
        (await AuthApi.GetAsync(otherClient, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        clock.Advance(TimeSpan.FromSeconds(1.9));
        (await AuthApi.GetAsync(otherClient, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        clock.Advance(TimeSpan.FromSeconds(0.2));
        (await AuthApi.GetAsync(otherClient, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Refresh tokens were revoked too; a new login carries the new roles.
        (await AuthApi.RefreshMobileAsync(client, user.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var again = await AuthApi.LoginAsync(client, email, password);
        (await AuthApi.MeAsync(client, again.AccessToken)).Roles.Should().Equal("Attendee", "EventOrganizer");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'user.roles_changed' AND entity_id = '{me.Id}'")).Should().Be(1);
    }

    [Fact]
    public async Task Locking_a_user_rejects_their_tokens_and_unlocking_lets_them_sign_in_again()
    {
        var client = fixture.Client();
        var (email, password) = await fixture.CreateConfirmedUserAsync(client, "locked");
        var admin = await AuthApi.LoginAsync(client, "admin@eventflow.test", fixture.DemoPassword);
        var user = await AuthApi.LoginAsync(client, email, password);
        var id = (await AuthApi.MeAsync(client, user.AccessToken)).Id;

        (await AuthApi.PostAsync(client, $"/api/v1/users/{id}/lock", accessToken: admin.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AuthApi.GetAsync(client, "/api/v1/me", user.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.RefreshMobileAsync(client, user.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.PostAsync(client, "/api/v1/auth/login", new { email, password })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await AuthApi.PostAsync(client, $"/api/v1/users/{id}/unlock", accessToken: admin.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AuthApi.LoginAsync(client, email, password);

        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action IN ('user.locked', 'user.unlocked') AND entity_id = '{id}'")).Should().Be(2);
    }
}
