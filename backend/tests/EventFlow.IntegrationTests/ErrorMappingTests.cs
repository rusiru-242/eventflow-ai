using EventFlow.Api.Configuration;
using EventFlow.Application.Common;
using FluentAssertions;

namespace EventFlow.IntegrationTests;

/// <summary>Database error kinds map to the documented ProblemDetails (docs/DATABASE_DESIGN.md §4.5).</summary>
public class ErrorMappingTests
{
    [Theory]
    [InlineData(DatabaseErrorKind.VenueConflict, 409, "venue-conflict")]
    [InlineData(DatabaseErrorKind.VenueBlocked, 409, "venue-blocked")]
    [InlineData(DatabaseErrorKind.VenueBlockConflict, 409, "venue-block-conflict")]
    [InlineData(DatabaseErrorKind.Duplicate, 409, "duplicate")]
    [InlineData(DatabaseErrorKind.ConcurrencyConflict, 409, "concurrency-conflict")]
    [InlineData(DatabaseErrorKind.CheckViolation, 422, "validation")]
    [InlineData(DatabaseErrorKind.ForeignKeyViolation, 422, "reference-not-found")]
    [InlineData(DatabaseErrorKind.AppendOnlyViolation, 500, "internal")]
    [InlineData(DatabaseErrorKind.ImmutableProposalViolation, 500, "internal")]
    public void Database_errors_map_to_documented_problems(DatabaseErrorKind kind, int status, string type)
    {
        var problem = DatabaseProblemMapping.For(kind);

        problem.Should().NotBeNull();
        problem!.Status.Should().Be(status);
        problem.Type.Should().Be(DatabaseProblemMapping.TypePrefix + type);
    }

    [Fact]
    public void Unknown_errors_are_not_mapped()
    {
        DatabaseProblemMapping.For(DatabaseErrorKind.None).Should().BeNull();
    }

    [Fact]
    public void Every_error_kind_is_covered()
    {
        Enum.GetValues<DatabaseErrorKind>().Where(k => k != DatabaseErrorKind.None)
            .Should().OnlyContain(k => DatabaseProblemMapping.For(k) != null);
    }
}
