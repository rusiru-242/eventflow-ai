using System.Net;
using System.Net.Http.Json;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>Passwords, tokens and hashes never reach audit_logs or the logs (all log levels captured).</summary>
public class SecretLeakTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Fact]
    public async Task No_password_token_or_hash_appears_in_audit_rows_or_logs()
    {
        var client = fixture.Client();
        var secrets = new List<string>();

        // Exercise every flow that handles a secret.
        var email = $"leak-{Guid.NewGuid():N}@example.test";
        const string password = "Leak-Check-Pass-1";
        const string wrongPassword = "Wrong-Leak-Pass-2";
        const string newPassword = "Leak-Check-Pass-3";
        const string changedPassword = "Leak-Check-Pass-4";
        secrets.AddRange([password, wrongPassword, newPassword, changedPassword]);

        await AuthApi.PostAsync(client, "/api/v1/auth/register", new { email, password, firstName = "L", lastName = "K" });
        var (userId, confirmToken) = fixture.Emails.LastLink(CapturingEmailSender.Confirmation, email);
        secrets.Add(confirmToken);
        await AuthApi.PostAsync(client, "/api/v1/auth/confirm-email", new { userId, token = confirmToken });
        await AuthApi.PostAsync(client, "/api/v1/auth/login", new { email, password = wrongPassword });

        var mobile = await AuthApi.LoginAsync(client, email, password);
        var web = await AuthApi.PostAsync(client, "/api/v1/auth/login", new { email, password });
        var webCookie = AuthApi.RefreshCookieValue(web)!;
        var webBody = (await web.Content.ReadFromJsonAsync<TokenBody>(AuthApi.Json))!;
        var rotated = (await (await AuthApi.RefreshMobileAsync(client, mobile.RefreshToken)).Content.ReadFromJsonAsync<TokenBody>(AuthApi.Json))!;
        await AuthApi.RefreshMobileAsync(client, mobile.RefreshToken); // reuse detection path
        secrets.AddRange([mobile.AccessToken, mobile.RefreshToken!, webCookie, webBody.AccessToken, rotated.AccessToken, rotated.RefreshToken!]);

        await AuthApi.PostAsync(client, "/api/v1/auth/forgot-password", new { email });
        var (_, resetToken) = fixture.Emails.LastLink(CapturingEmailSender.PasswordReset, email);
        secrets.Add(resetToken);
        (await AuthApi.PostAsync(client, "/api/v1/auth/reset-password", new { userId, token = resetToken, newPassword }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var session = await AuthApi.LoginAsync(client, email, newPassword);
        await AuthApi.PostAsync(client, "/api/v1/me/change-password", new { currentPassword = newPassword, newPassword = changedPassword }, session.AccessToken);
        secrets.AddRange([session.AccessToken, session.RefreshToken!]);

        // Stored secrets: refresh-token hashes (hex and base64), password hashes and security stamps of every user.
        await using (var command = fixture.Database.Owner.CreateCommand(
                         "SELECT encode(token_hash, 'hex'), encode(token_hash, 'base64') FROM refresh_tokens"))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                secrets.Add(reader.GetString(0));
                secrets.Add(reader.GetString(1));
            }
        }

        await using (var command = fixture.Database.Owner.CreateCommand("SELECT password_hash, security_stamp FROM users"))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                if (!reader.IsDBNull(0))
                {
                    secrets.Add(reader.GetString(0));
                }

                if (!reader.IsDBNull(1))
                {
                    secrets.Add(reader.GetString(1));
                }
            }
        }

        var audit = new List<string>();
        await using (var command = fixture.Database.Owner.CreateCommand(
                         "SELECT action || ' ' || entity_type || ' ' || entity_id || ' ' || changes::text FROM audit_logs"))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                audit.Add(reader.GetString(0));
            }
        }

        audit.Should().Contain(a => a.StartsWith("auth.login_failed", StringComparison.Ordinal));
        audit.Should().Contain(a => a.StartsWith("auth.refresh_reuse_detected", StringComparison.Ordinal));
        fixture.Logs.Lines.Should().NotBeEmpty();
        secrets.Should().OnlyContain(s => s.Length >= 8);

        foreach (var secret in secrets.Distinct())
        {
            audit.Should().NotContain(a => a.Contains(secret, StringComparison.Ordinal), "audit rows must not contain secrets");
            fixture.Logs.Lines.Should().NotContain(l => l.Contains(secret, StringComparison.Ordinal), "logs must not contain secrets");
        }

        // The generic audit trail ran (user/profile rows), without the sensitive columns.
        audit.Should().Contain(a => a.StartsWith("ApplicationUser.", StringComparison.Ordinal));
        audit.Should().NotContain(a => a.Contains("PasswordHash", StringComparison.Ordinal) || a.Contains("SecurityStamp", StringComparison.Ordinal));
        audit.Should().NotContain(a => a.StartsWith("RefreshToken.", StringComparison.Ordinal));
    }
}
