using System.Security.Cryptography;
using System.Text;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventFlow.UnitTests.Auth;

public class TokenTests
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static JwtOptions Options() => new()
    {
        Issuer = "issuer",
        Audience = "audience",
        SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
    };

    private static readonly AccessTokenSubject Subject = new(
        Guid.CreateVersion7(), "ada@example.test", "Ada Lovelace", "STAMP-1",
        ["EventOrganizer", "Attendee"], ["events.create", "registrations.create"], Guid.CreateVersion7());

    [Fact]
    public async Task Access_token_has_the_designed_claims_and_a_15_minute_lifetime()
    {
        var options = Options();
        var now = DateTimeOffset.UtcNow;
        var (token, expires) = new AccessTokenService(Microsoft.Extensions.Options.Options.Create(options), new FixedTime(now)).Create(Subject);

        expires.Should().Be(now.AddMinutes(15));
        var jwt = new JsonWebToken(token);
        jwt.Alg.Should().Be(SecurityAlgorithms.HmacSha256);
        jwt.Issuer.Should().Be("issuer");
        jwt.Audiences.Should().Equal("audience");
        jwt.GetClaim(AuthClaims.Subject).Value.Should().Be(Subject.UserId.ToString());
        jwt.GetClaim(AuthClaims.Email).Value.Should().Be("ada@example.test");
        jwt.GetClaim(AuthClaims.Name).Value.Should().Be("Ada Lovelace");
        jwt.Claims.Where(c => c.Type == AuthClaims.Role).Select(c => c.Value).Should().Equal("Attendee", "EventOrganizer");
        jwt.Claims.Where(c => c.Type == AuthClaims.Permission).Select(c => c.Value).Should().Equal("events.create", "registrations.create");
        jwt.GetClaim(AuthClaims.SecurityStampHash).Value.Should().Be(TokenHashing.SecurityStampHash("STAMP-1")).And.NotContain("STAMP");
        jwt.GetClaim(AuthClaims.TokenId).Value.Should().NotBeNullOrEmpty();
        token.Length.Should().BeLessThan(1500, "the token must stay small");

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, AccessTokenService.ValidationParameters(options));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Expired_tampered_and_foreign_tokens_are_rejected()
    {
        var options = Options();
        var clock = new FixedTime(DateTimeOffset.UtcNow.AddMinutes(-20));
        var service = new AccessTokenService(Microsoft.Extensions.Options.Options.Create(options), clock);
        var handler = new JsonWebTokenHandler();
        var parameters = AccessTokenService.ValidationParameters(options);

        var (expired, _) = service.Create(Subject);
        (await handler.ValidateTokenAsync(expired, parameters)).IsValid.Should().BeFalse();

        clock.Now = DateTimeOffset.UtcNow;
        var (valid, _) = service.Create(Subject);
        var parts = valid.Split('.');
        var tampered = parts[0] + "." + Base64UrlEncoder.Encode("{\"sub\":\"x\"}") + "." + parts[2];
        (await handler.ValidateTokenAsync(tampered, parameters)).IsValid.Should().BeFalse();

        var other = AccessTokenService.ValidationParameters(Options());
        (await handler.ValidateTokenAsync(valid, other)).IsValid.Should().BeFalse();

        // "alg": "none" is never accepted.
        var unsigned = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." + parts[1] + ".";
        (await handler.ValidateTokenAsync(unsigned, parameters)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Refresh_tokens_are_256_bit_random_base64url_and_stored_as_SHA256()
    {
        var (token, hash) = TokenHashing.NewRefreshToken();

        token.Should().HaveLength(43).And.MatchRegex("^[A-Za-z0-9_-]+$");
        WebEncoders.Base64UrlDecode(token).Should().HaveCount(32);
        hash.Should().Equal(SHA256.HashData(Encoding.UTF8.GetBytes(token))).And.HaveCount(32);
        TokenHashing.HashRefreshToken(token).Should().Equal(hash);
        TokenHashing.LooksLikeRefreshToken(token).Should().BeTrue();

        Enumerable.Range(0, 1000).Select(_ => TokenHashing.NewRefreshToken().Token).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Malformed_refresh_tokens_are_recognised(string? token) =>
        TokenHashing.LooksLikeRefreshToken(token).Should().BeFalse();

    [Fact]
    public void Security_stamp_hash_is_deterministic_short_and_does_not_reveal_the_stamp()
    {
        var hash = TokenHashing.SecurityStampHash("ABC123");

        hash.Should().HaveLength(22).And.Be(TokenHashing.SecurityStampHash("ABC123"));
        TokenHashing.SecurityStampHash("ABC124").Should().NotBe(hash);
        TokenHashing.SecurityStampHash(null).Should().HaveLength(22);
    }

    [Fact]
    public void Jwt_options_report_problems_without_the_key()
    {
        var weak = new JwtOptions { Issuer = "i", Audience = "a", SigningKey = "too-short-secret" };

        var problems = weak.Validate();

        problems.Should().ContainSingle().Which.Should().Contain("too short").And.NotContain("too-short-secret");
        new JwtOptions().Validate().Should().HaveCount(3);
        Options().Validate().Should().BeEmpty();
        new JwtOptions { Issuer = "i", Audience = "a", SigningKey = new string('k', 32), SecurityStampCacheSeconds = 120 }
            .Validate().Should().ContainSingle().Which.Should().Contain("SecurityStampCacheSeconds");
    }
}
