using System.Text.Json;
using EventFlow.Api.Configuration;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Tickets;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace EventFlow.UnitTests.Events;

public class SlugGeneratorTests
{
    [Theory]
    [InlineData("Harbour Jazz Night", "harbour-jazz-night")]
    [InlineData("  Café   Déjà-vu!! 2027 ", "cafe-deja-vu-2027")]
    [InlineData("---", "event")]
    [InlineData("කොළඹ", "event")]
    [InlineData("A__B", "a-b")]
    public void Makes_lowercase_hyphenated_ascii(string title, string expected)
    {
        SlugGenerator.From(title).Should().Be(expected);
        SlugGenerator.IsValid(SlugGenerator.From(title)).Should().BeTrue();
    }

    [Fact]
    public void Respects_the_maximum_length_without_a_trailing_hyphen()
    {
        var slug = SlugGenerator.From(new string('a', 140) + " " + new string('b', 40));
        slug.Length.Should().BeLessThanOrEqualTo(150);
        slug.Should().NotEndWith("-");
    }

    [Fact]
    public void Suffixes_count_from_two()
    {
        SlugGenerator.WithSuffix("jazz", 1).Should().Be("jazz");
        SlugGenerator.WithSuffix("jazz", 2).Should().Be("jazz-2");
        SlugGenerator.IsValid("Jazz").Should().BeFalse();
        SlugGenerator.IsValid("jazz--night").Should().BeFalse();
    }
}

public class QrTicketSignerTests
{
    private static readonly Guid TicketId = Guid.NewGuid();
    private static readonly Guid EventId = Guid.NewGuid();
    private const string Code = "abcdefghijklmnopqrstuv";

    private static QrTicketSigner Signer(string key = "0123456789abcdef0123456789abcdef-test") =>
        new(Options.Create(new QrOptions { SigningKey = key }));

    [Fact]
    public void Signs_and_verifies_without_putting_the_code_in_the_payload()
    {
        var payload = Signer().Sign(TicketId, EventId, Code);
        payload.Split('.').Should().HaveCount(4).And.StartWith("1");
        payload.Should().NotContain(Code);

        QrTicketSigner.TryParse(payload, out var parsed).Should().BeTrue();
        parsed.TicketId.Should().Be(TicketId);
        parsed.EventId.Should().Be(EventId);
        Signer().Verify(parsed, Code).Should().BeTrue();
    }

    [Fact]
    public void Fails_with_another_code_key_or_event()
    {
        var payload = Signer().Sign(TicketId, EventId, Code);
        QrTicketSigner.TryParse(payload, out var parsed).Should().BeTrue();
        Signer().Verify(parsed, Code + "x").Should().BeFalse();
        Signer("another-key-another-key-another-key!!").Verify(parsed, Code).Should().BeFalse();
        Signer().Verify(parsed with { EventId = Guid.NewGuid() }, Code).Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.abc")]
    [InlineData("2.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("1.AAAA.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("1.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA.AA")]
    [InlineData("1.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA.extra")]
    [InlineData("1.!!!!!!!!!!!!!!!!!!!!!!.AAAAAAAAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Rejects_malformed_payloads(string payload) =>
        QrTicketSigner.TryParse(payload, out _).Should().BeFalse();

    [Fact]
    public void Keys_shorter_than_32_bytes_are_refused()
    {
        QrOptions.Validate(new QrOptions { SigningKey = new string('k', 31) }).Should().NotBeNull();
        QrOptions.Validate(new QrOptions { SigningKey = new string('k', 32) }).Should().BeNull();
        QrOptions.Validate(new QrOptions()).Should().Contain("Qr:SigningKey");
    }
}

public class ApiConventionTests
{
    [Theory]
    [InlineData(null, null, 1, 20)]
    [InlineData(3, 100, 3, 100)]
    public void Paging_accepts_defaults_and_bounds(int? page, int? size, int expectedPage, int expectedSize)
    {
        PageRequest.TryCreate(page, size, out var request, out var error).Should().BeTrue(error);
        request.Should().Be(new PageRequest(expectedPage, expectedSize));
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(-5, 10)]
    public void Paging_rejects_out_of_range_values(int page, int size) =>
        PageRequest.TryCreate(page, size, out _, out _).Should().BeFalse();

    [Fact]
    public void Paged_response_computes_total_pages()
    {
        PagedResponse<int>.Create([1, 2], new PageRequest(1, 2), 5).TotalPages.Should().Be(3);
        PagedResponse<int>.Create([], new PageRequest(1, 20), 0).TotalPages.Should().Be(0);
    }

    [Theory]
    [InlineData(null, "updatedAt", true)]
    [InlineData("title", "title", false)]
    [InlineData("TITLE:desc", "title", true)]
    [InlineData("startsAt:asc", "startsAt", false)]
    public void Sorting_uses_the_allow_list(string? value, string field, bool descending)
    {
        SortRequest.TryParse(value, ["updatedAt", "title", "startsAt"], new SortRequest("updatedAt", true), out var sort, out _)
            .Should().BeTrue();
        sort.Should().Be(new SortRequest(field, descending));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("title:sideways")]
    [InlineData("title;drop table events")]
    public void Sorting_rejects_unknown_fields_and_directions(string value) =>
        SortRequest.TryParse(value, ["title"], new SortRequest("title", false), out _, out var error).Should().BeFalse(error);

    [Theory]
    [InlineData("2027-03-01T09:30:00Z", true)]
    [InlineData("2027-03-01T09:30:00.123Z", true)]
    [InlineData("2027-03-01T09:30:00+00:00", true)]
    [InlineData("2027-03-01T09:30:00", false)]
    [InlineData("2027-03-01T09:30:00+05:30", false)]
    [InlineData("2027-03-01", false)]
    [InlineData("tomorrow", false)]
    public void Times_must_be_explicit_utc(string text, bool ok)
    {
        UtcDateTime.TryParse(text, out var value).Should().Be(ok);
        if (ok)
        {
            value.Kind.Should().Be(DateTimeKind.Utc);
            value.Hour.Should().Be(9);
        }
    }

    [Fact]
    public void Json_writes_utc_with_z_and_rejects_offsetless_input()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        JsonConfiguration.Apply(options);
        JsonSerializer.Serialize(new DateTime(2027, 3, 1, 9, 30, 0, DateTimeKind.Utc), options).Should().Be("\"2027-03-01T09:30:00Z\"");
        JsonSerializer.Serialize(EventStatus.Published, options).Should().Be("\"Published\"");
        var act = () => JsonSerializer.Deserialize<DateTime>("\"2027-03-01T09:30:00\"", options);
        act.Should().Throw<JsonException>().WithMessage("*UTC*");
        JsonSerializer.Deserialize<DateTime?>("null", options).Should().BeNull();
    }

    [Theory]
    [InlineData("0", true, "0.00")]
    [InlineData("1500", true, "1500.00")]
    [InlineData("1500.5", true, "1500.50")]
    [InlineData("1500.55", true, "1500.55")]
    [InlineData("1500.555", false, null)]
    [InlineData("-1", false, null)]
    [InlineData("1e3", false, null)]
    [InlineData("1,500.00", false, null)]
    public void Money_is_a_two_decimal_string(string text, bool ok, string? formatted)
    {
        Money.TryParse(text, out var amount).Should().Be(ok);
        if (ok)
        {
            Money.Format(amount).Should().Be(formatted);
        }
    }

    [Fact]
    public void If_match_must_be_one_strong_etag()
    {
        static HttpRequest With(string? value)
        {
            var http = new DefaultHttpContext();
            if (value is not null)
            {
                http.Request.Headers.IfMatch = value;
            }

            return http.Request;
        }

        EntityTags.Optional(With(null)).Should().BeNull();
        EntityTags.Optional(With("\"42\"")).Should().Be(42u);
        foreach (var bad in new[] { "W/\"42\"", "*", "42", "\"42\", \"43\"", "\"x\"" })
        {
            var act = () => EntityTags.Optional(With(bad));
            act.Should().Throw<ProblemException>().Which.Status.Should().Be(412, bad);
        }

        var missing = () => EntityTags.Required(With(null));
        missing.Should().Throw<ProblemException>().Which.Status.Should().Be(428);
    }
}
