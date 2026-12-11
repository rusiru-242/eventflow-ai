using System.Net;
using System.Net.Http.Json;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>End-to-end account flows against the API, connected as eventflow_app to a seeded test database.</summary>
public class AuthFlowTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly HttpClient _client = fixture.Client();

    private Task<long> CountAuditAsync(string action, string entityId) => fixture.Database.ScalarAsync<long>(
        $"SELECT count(*) FROM audit_logs WHERE action = '{action}' AND entity_id = '{entityId}'");

    private Task<Guid> UserIdAsync(string email) => fixture.Database.ScalarAsync<Guid>(
        $"SELECT id FROM users WHERE normalized_email = '{email.ToUpperInvariant()}'");

    // 1 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Register_requires_email_confirmation_then_login_and_me_show_the_Attendee_role()
    {
        var email = $"new-{Guid.NewGuid():N}@example.test";
        const string password = "Correct-Horse-9";

        var register = await AuthApi.PostAsync(_client, "/api/v1/auth/register",
            new { email, password, firstName = "Ada", lastName = "Lovelace", timeZone = "Asia/Colombo" });
        register.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var beforeConfirm = await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password });
        beforeConfirm.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await beforeConfirm.Content.ReadFromJsonAsync<ProblemDetails>())!.Type.Should().EndWith("email-not-confirmed");

        // The wrong password on an unconfirmed account gets the generic answer (no hint that the account exists).
        (await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password = "Wrong-Password-1" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (userId, token) = fixture.Emails.LastLink(CapturingEmailSender.Confirmation, email);
        (await AuthApi.PostAsync(_client, "/api/v1/auth/confirm-email", new { userId, token }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var tokens = await AuthApi.LoginAsync(_client, email, password);
        var me = await AuthApi.MeAsync(_client, tokens.AccessToken);

        me.Id.Should().Be(userId);
        me.Email.Should().Be(email);
        me.FirstName.Should().Be("Ada");
        me.TimeZone.Should().Be("Asia/Colombo");
        me.Roles.Should().Equal("Attendee");
        me.Permissions.Should().BeEquivalentTo("registrations.create", "registrations.manage_own");

        (await CountAuditAsync("user.registered", userId.ToString())).Should().Be(1);
        (await CountAuditAsync("auth.login_succeeded", userId.ToString())).Should().Be(1);
    }

    [Fact]
    public async Task Register_with_an_existing_email_answers_the_same_and_sends_a_notice_instead()
    {
        var (email, _) = await fixture.CreateConfirmedUserAsync(_client);

        var again = await AuthApi.PostAsync(_client, "/api/v1/auth/register",
            new { email, password = "Another-Pass-1", firstName = "X", lastName = "Y" });

        again.StatusCode.Should().Be(HttpStatusCode.Accepted);
        fixture.Emails.Count(CapturingEmailSender.AlreadyRegistered, email).Should().Be(1);
        fixture.Emails.Count(CapturingEmailSender.Confirmation, email).Should().Be(1);
    }

    [Theory]
    [InlineData("short1A!", "password")]          // too short
    [InlineData("alllowercaseletters", "password")] // one class
    [InlineData("lowercase123456", "password")]    // two classes
    public async Task Register_rejects_weak_passwords(string password, string field)
    {
        var response = await AuthApi.PostAsync(_client, "/api/v1/auth/register",
            new { email = $"weak-{Guid.NewGuid():N}@example.test", password, firstName = "A", lastName = "B" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey(field);
    }

    // 2 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_login_then_fails_with_the_generic_message()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "lockout");
        var userId = await UserIdAsync(email);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            (await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password = "Wrong-Pass-" + attempt }))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await fixture.Database.ScalarAsync<int>($"SELECT access_failed_count FROM users WHERE id = '{userId}'"))
                .Should().Be(attempt);
        }

        (await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password = "Wrong-Pass-5" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await fixture.Database.ScalarAsync<DateTime?>($"SELECT lockout_end FROM users WHERE id = '{userId}'"))
            .Should().BeCloseTo(DateTime.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));

        // Even the right password fails now, with exactly the same answer as a wrong one.
        var locked = await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password });
        var unknown = await AuthApi.PostAsync(_client, "/api/v1/auth/login",
            new { email = "nobody-" + Guid.NewGuid().ToString("N") + "@example.test", password });

        locked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var lockedProblem = await locked.Content.ReadFromJsonAsync<ProblemDetails>();
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<ProblemDetails>();
        lockedProblem!.Title.Should().Be("Invalid email or password.").And.Be(unknownProblem!.Title);

        (await CountAuditAsync("auth.locked_out", userId.ToString())).Should().Be(1);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'auth.login_failed' AND entity_id = '{userId}' AND changes->>'reason' = 'locked_out'"))
            .Should().Be(1);
    }

    // 3 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Refresh_rotates_and_reusing_a_rotated_token_revokes_the_whole_family()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "rotation");
        var userId = await UserIdAsync(email);
        var first = await AuthApi.LoginAsync(_client, email, password);

        var rotated = await AuthApi.RefreshMobileAsync(_client, first.RefreshToken);
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = (await rotated.Content.ReadFromJsonAsync<TokenBody>(AuthApi.Json))!;
        second.RefreshToken.Should().NotBe(first.RefreshToken);
        (await AuthApi.MeAsync(_client, second.AccessToken)).Id.Should().Be(userId);

        // The old token is rejected, and presenting it is treated as theft: the newest token dies too.
        (await AuthApi.RefreshMobileAsync(_client, first.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountAuditAsync("auth.refresh_reuse_detected", userId.ToString())).Should().Be(1);
        (await AuthApi.RefreshMobileAsync(_client, second.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The newest token was revoked with its family; presenting it is reported again.
        (await CountAuditAsync("auth.refresh_reuse_detected", userId.ToString())).Should().Be(2);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM refresh_tokens WHERE user_id = '{userId}' AND revoke_reason = 'ReuseDetected'"))
            .Should().Be(1);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM refresh_tokens WHERE user_id = '{userId}' AND revoked_at IS NULL")).Should().Be(0);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(DISTINCT family_id) FROM refresh_tokens WHERE user_id = '{userId}'")).Should().Be(1);
    }

    [Fact]
    public async Task Refresh_rejects_unknown_and_malformed_tokens()
    {
        (await AuthApi.RefreshMobileAsync(_client, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.RefreshMobileAsync(_client, "not-a-token")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.RefreshMobileAsync(_client, new string('A', 43))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.PostAsync(_client, "/api/v1/auth/refresh")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // 4 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Logout_ends_only_the_current_session_and_logout_all_ends_every_session()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "logout");
        var phone = await AuthApi.LoginAsync(_client, email, password);
        var tablet = await AuthApi.LoginAsync(_client, email, password);
        var laptop = await AuthApi.LoginAsync(_client, email, password);

        (await AuthApi.PostAsync(_client, "/api/v1/auth/logout", new { refreshToken = phone.RefreshToken },
            accessToken: phone.AccessToken, mobile: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AuthApi.RefreshMobileAsync(_client, phone.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var tabletRotated = await AuthApi.RefreshMobileAsync(_client, tablet.RefreshToken);
        tabletRotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var tablet2 = (await tabletRotated.Content.ReadFromJsonAsync<TokenBody>(AuthApi.Json))!;

        (await AuthApi.PostAsync(_client, "/api/v1/auth/logout-all", accessToken: laptop.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AuthApi.RefreshMobileAsync(_client, tablet2.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.RefreshMobileAsync(_client, laptop.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // logout-all also outdates the access tokens (new security stamp).
        (await AuthApi.GetAsync(_client, "/api/v1/me", laptop.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var userId = await UserIdAsync(email);
        (await CountAuditAsync("auth.logout", userId.ToString())).Should().Be(1);
        (await CountAuditAsync("auth.logout_all", userId.ToString())).Should().Be(1);
    }

    [Fact]
    public async Task Logout_requires_authentication()
    {
        (await AuthApi.PostAsync(_client, "/api/v1/auth/logout")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.PostAsync(_client, "/api/v1/auth/logout-all")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // 5 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Web_clients_get_the_refresh_token_only_as_a_strict_HttpOnly_cookie()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "web");

        var login = await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await login.Content.ReadAsStringAsync();
        body.Should().Contain("accessToken").And.NotContain("refreshToken");

        var cookie = AuthApi.RefreshCookieHeader(login);
        cookie.Should().NotBeNull();
        var attributes = cookie!.Split(';').Select(a => a.Trim().ToLowerInvariant()).ToList();
        attributes.Should().Contain("httponly").And.Contain("samesite=strict").And.Contain("path=/api/v1/auth")
            .And.Contain("secure"); // "Testing" is not Development, so the cookie is Secure
        attributes.Should().Contain(a => a.StartsWith("expires=", StringComparison.Ordinal));

        // The cookie (not a body field) is what refreshes a web session; a new cookie replaces it.
        var value = AuthApi.RefreshCookieValue(login);
        var refreshed = await AuthApi.PostAsync(_client, "/api/v1/auth/refresh", cookie: value);
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        AuthApi.RefreshCookieValue(refreshed).Should().NotBeNullOrEmpty().And.NotBe(value);
        (await refreshed.Content.ReadAsStringAsync()).Should().NotContain("refreshToken");

        // A refresh token in the body is ignored for web clients.
        (await AuthApi.PostAsync(_client, "/api/v1/auth/refresh", new { refreshToken = value }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Mobile_clients_get_the_refresh_token_in_the_body_and_no_cookie()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "mobile");

        var login = await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password }, mobile: true);

        login.StatusCode.Should().Be(HttpStatusCode.OK);
        AuthApi.RefreshCookieHeader(login).Should().BeNull();
        var tokens = (await login.Content.ReadFromJsonAsync<TokenBody>(AuthApi.Json))!;
        tokens.RefreshToken.Should().HaveLength(43);
        tokens.TokenType.Should().Be("Bearer");
        tokens.AccessTokenExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
        tokens.RefreshTokenExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(14), TimeSpan.FromMinutes(1));
    }

    // 11 -----------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_answers_202_for_unknown_emails_without_sending_anything()
    {
        var email = $"ghost-{Guid.NewGuid():N}@example.test";

        var response = await AuthApi.PostAsync(_client, "/api/v1/auth/forgot-password", new { email });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        fixture.Emails.Sent.Should().NotContain(m => m.Email == email);
    }

    [Fact]
    public async Task Forgot_and_reset_password_set_a_new_password_and_end_every_session()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "reset");
        var session = await AuthApi.LoginAsync(_client, email, password);

        (await AuthApi.PostAsync(_client, "/api/v1/auth/forgot-password", new { email }))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        var (userId, token) = fixture.Emails.LastLink(CapturingEmailSender.PasswordReset, email);

        (await AuthApi.PostAsync(_client, "/api/v1/auth/reset-password", new { userId, token = token + "x", newPassword = "Brand-New-Pass-7" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.PostAsync(_client, "/api/v1/auth/reset-password", new { userId, token, newPassword = "Brand-New-Pass-7" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AuthApi.RefreshMobileAsync(_client, session.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.GetAsync(_client, "/api/v1/me", session.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.PostAsync(_client, "/api/v1/auth/login", new { email, password })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AuthApi.LoginAsync(_client, email, "Brand-New-Pass-7");

        // The token is single-use.
        (await AuthApi.PostAsync(_client, "/api/v1/auth/reset-password", new { userId, token, newPassword = "Another-New-Pass-8" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Change_password_needs_the_current_password_and_ends_every_session()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "change");
        var session = await AuthApi.LoginAsync(_client, email, password);

        (await AuthApi.PostAsync(_client, "/api/v1/me/change-password",
                new { currentPassword = "Not-The-Pass-1", newPassword = "Changed-Pass-42" }, session.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.PostAsync(_client, "/api/v1/me/change-password",
                new { currentPassword = password, newPassword = "Changed-Pass-42" }, session.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AuthApi.RefreshMobileAsync(_client, session.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AuthApi.LoginAsync(_client, email, "Changed-Pass-42");
    }

    [Fact]
    public async Task Profile_update_is_validated_and_saved()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "profile");
        var session = await AuthApi.LoginAsync(_client, email, password);

        (await AuthApi.SendAsync(_client, HttpMethod.Put, "/api/v1/me/profile",
                new { firstName = "Grace", lastName = "Hopper", timeZone = "Not/AZone" }, session.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.SendAsync(_client, HttpMethod.Put, "/api/v1/me/profile",
                new { firstName = "Grace", lastName = "Hopper", timeZone = "Europe/London" }, session.AccessToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var me = await AuthApi.MeAsync(_client, session.AccessToken);
        (me.FirstName, me.LastName, me.TimeZone).Should().Be(("Grace", "Hopper", "Europe/London"));
    }

    [Fact]
    public async Task Tokens_signed_with_another_key_or_missing_are_rejected()
    {
        (await AuthApi.GetAsync(_client, "/api/v1/me", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await using var other = new DatabaseApiFactory(fixture.Database.AppConnectionString);
        var otherClient = other.CreateClient();
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "foreign");
        var foreign = await AuthApi.LoginAsync(otherClient, email, password);

        (await AuthApi.GetAsync(_client, "/api/v1/me", foreign.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthApi.GetAsync(_client, "/api/v1/me", foreign.AccessToken[..^4] + "AAAA"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
