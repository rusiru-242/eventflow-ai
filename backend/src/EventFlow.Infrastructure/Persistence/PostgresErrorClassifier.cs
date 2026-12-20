using EventFlow.Application.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.Infrastructure.Persistence;

/// <summary>Maps PostgreSQL SQLSTATEs (docs/DATABASE_DESIGN.md §4.5) to <see cref="DatabaseErrorKind"/>.</summary>
public sealed class PostgresErrorClassifier : IDatabaseErrorClassifier
{
    public DatabaseErrorKind Classify(Exception exception)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            return DatabaseErrorKind.ConcurrencyConflict;
        }

        var postgres = Find(exception);
        return postgres?.SqlState switch
        {
            "23P01" => DatabaseErrorKind.VenueConflict,
            "EF001" => DatabaseErrorKind.VenueBlocked,
            "EF002" => DatabaseErrorKind.VenueBlockConflict,
            "EF003" => DatabaseErrorKind.AppendOnlyViolation,
            "EF004" => DatabaseErrorKind.ImmutableProposalViolation,
            "22021" or "22P05" => DatabaseErrorKind.InvalidText,
            PostgresErrorCodes.UniqueViolation => DatabaseErrorKind.Duplicate,
            PostgresErrorCodes.CheckViolation => DatabaseErrorKind.CheckViolation,
            PostgresErrorCodes.ForeignKeyViolation => DatabaseErrorKind.ForeignKeyViolation,
            _ => DatabaseErrorKind.None,
        };
    }

    private static PostgresException? Find(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}
