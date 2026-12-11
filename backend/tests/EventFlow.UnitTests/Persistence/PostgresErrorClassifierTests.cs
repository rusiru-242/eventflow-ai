using EventFlow.Application.Common;
using EventFlow.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.UnitTests.Persistence;

public class PostgresErrorClassifierTests
{
    private readonly PostgresErrorClassifier _classifier = new();

    [Theory]
    [InlineData("23P01", DatabaseErrorKind.VenueConflict)]
    [InlineData("EF001", DatabaseErrorKind.VenueBlocked)]
    [InlineData("EF002", DatabaseErrorKind.VenueBlockConflict)]
    [InlineData("EF003", DatabaseErrorKind.AppendOnlyViolation)]
    [InlineData("EF004", DatabaseErrorKind.ImmutableProposalViolation)]
    [InlineData("23505", DatabaseErrorKind.Duplicate)]
    [InlineData("23514", DatabaseErrorKind.CheckViolation)]
    [InlineData("23503", DatabaseErrorKind.ForeignKeyViolation)]
    [InlineData("42501", DatabaseErrorKind.None)]
    public void Sqlstates_are_classified_directly_and_when_wrapped_by_EF(string sqlState, DatabaseErrorKind expected)
    {
        var postgres = new PostgresException("message", "ERROR", "ERROR", sqlState);

        _classifier.Classify(postgres).Should().Be(expected);
        _classifier.Classify(new DbUpdateException("save failed", postgres)).Should().Be(expected);
    }

    [Fact]
    public void Concurrency_exceptions_are_conflicts()
    {
        _classifier.Classify(new DbUpdateConcurrencyException("stale")).Should().Be(DatabaseErrorKind.ConcurrencyConflict);
    }

    [Fact]
    public void Other_exceptions_are_not_database_errors()
    {
        _classifier.Classify(new InvalidOperationException("x")).Should().Be(DatabaseErrorKind.None);
    }
}
