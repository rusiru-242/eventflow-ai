using System.Net;
using System.Security.Claims;
using System.Text;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventFlow.IntegrationTests.Security;

/// <summary>
/// Hostile access tokens against a protected endpoint: <c>alg: none</c>, wrong audience or issuer, an expired token, a token
/// whose payload was edited after signing, and a correctly signed token for a user that does not exist or with a stale
/// security stamp. Every one must be a 401 and none may reach the handler.
/// </summary>
public class TokenAttackTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Protected = "/api/v1/me";

    private JwtOptions Options => fixture.Factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

    private static string Base64Url(string text) => Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(text));

    private string Sign(string issuer, string audience, TimeSpan? expiresIn = null, Guid? subject = null, string stamp = "bogus",
        params Claim[] extra)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new(AuthClaims.Subject, (subject ?? Guid.NewGuid()).ToString()), new(AuthClaims.Email, "ghost@example.com"),
            new(AuthClaims.Role, "SystemAdministrator"), new(AuthClaims.Permission, "users.manage"), new(AuthClaims.SecurityStampHash, stamp),
            new(AuthClaims.TokenId, Guid.NewGuid().ToString()),
        };
        claims.AddRange(extra);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now.AddMinutes(-30),
            NotBefore = now.AddMinutes(-30),
            Expires = now + (expiresIn ?? TimeSpan.FromMinutes(10)),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(AccessTokenService.ValidationParameters(Options).IssuerSigningKey, SecurityAlgorithms.HmacSha256),
        });
    }

    private async Task<HttpStatusCode> StatusAsync(string token) =>
        (await AuthApi.GetAsync(fixture.Client(), Protected, token)).StatusCode;

    [Fact]
    public async Task An_unsigned_alg_none_token_is_refused_even_with_every_claim_of_an_administrator()
    {
        var header = Base64Url("""{"alg":"none","typ":"JWT"}""");
        var payload = Base64Url($$"""{"sub":"{{Guid.NewGuid()}}","iss":"{{Options.Issuer}}","aud":"{{Options.Audience}}","role":"SystemAdministrator","perm":"users.manage","exp":{{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}}}""");

        (await StatusAsync($"{header}.{payload}.")).Should().Be(HttpStatusCode.Unauthorized);
        (await StatusAsync($"{header}.{payload}")).Should().Be(HttpStatusCode.Unauthorized);
        (await StatusAsync($"{Base64Url("""{"alg":"None","typ":"JWT"}""")}.{payload}.")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_asymmetric_header_cannot_be_used_to_confuse_the_signature_check()
    {
        // The classic key-confusion attempt: claim RS256 while the signature is an HMAC.
        var header = Base64Url("""{"alg":"RS256","typ":"JWT"}""");
        var payload = Base64Url($$"""{"sub":"{{Guid.NewGuid()}}","iss":"{{Options.Issuer}}","aud":"{{Options.Audience}}","exp":{{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}}}""");
        (await StatusAsync($"{header}.{payload}.{Base64Url("not-a-signature")}")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_audience_wrong_issuer_and_expired_tokens_are_refused_although_correctly_signed()
    {
        var o = Options;
        (await StatusAsync(Sign(o.Issuer, "someone-else"))).Should().Be(HttpStatusCode.Unauthorized, "wrong audience");
        (await StatusAsync(Sign("someone-else", o.Audience))).Should().Be(HttpStatusCode.Unauthorized, "wrong issuer");
        (await StatusAsync(Sign(o.Issuer, o.Audience, expiresIn: TimeSpan.FromMinutes(-5)))).Should().Be(HttpStatusCode.Unauthorized, "expired");
    }

    [Fact]
    public async Task A_correctly_signed_token_for_a_user_that_does_not_exist_or_with_a_stale_stamp_is_refused()
    {
        var o = Options;
        (await StatusAsync(Sign(o.Issuer, o.Audience))).Should().Be(HttpStatusCode.Unauthorized, "unknown subject");

        var user = await new EventKit(fixture).NewUserAsync();
        (await StatusAsync(Sign(o.Issuer, o.Audience, subject: user.Id, stamp: "stale"))).Should().Be(HttpStatusCode.Unauthorized,
            "the stamp does not match the user's current security stamp");
    }

    [Fact]
    public async Task Editing_the_payload_of_a_real_token_breaks_its_signature()
    {
        var token = (await new EventKit(fixture).NewUserAsync()).Token;
        var parts = token.Split('.');
        var forged = Base64Url(Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("\"role\":\"Attendee\"", "\"role\":\"SystemAdministrator\"", StringComparison.Ordinal));
        forged.Should().NotBe(parts[1], "the token carries the Attendee role that the forgery replaces");

        (await StatusAsync($"{parts[0]}.{forged}.{parts[2]}")).Should().Be(HttpStatusCode.Unauthorized);
        (await StatusAsync(token)).Should().Be(HttpStatusCode.OK, "control: the untouched token works");
    }

    [Fact]
    public async Task Login_answers_the_same_for_an_unknown_email_and_a_wrong_password()
    {
        var (email, _) = await fixture.CreateConfirmedUserAsync(fixture.Client(), "enum");
        var wrongPassword = await AuthApi.PostAsync(fixture.Client(), "/api/v1/auth/login", new { email, password = "Not-The-Password-9" });
        var unknownEmail = await AuthApi.PostAsync(fixture.Client(), "/api/v1/auth/login", new { email = $"nobody-{Guid.NewGuid():N}@example.com", password = "Not-The-Password-9" });

        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknownEmail.StatusCode.Should().Be(wrongPassword.StatusCode);
        var a = await EventKit.JsonAsync(wrongPassword);
        var b = await EventKit.JsonAsync(unknownEmail);
        b["type"]!.ToString().Should().Be(a["type"]!.ToString());
        b["title"]!.ToString().Should().Be(a["title"]!.ToString());
        b["detail"]?.ToString().Should().Be(a["detail"]?.ToString(), "the message must not say which half was wrong");
    }
}
