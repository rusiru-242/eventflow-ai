using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.Infrastructure.Common;

internal static class DbErrors
{
    /// <summary>True if <paramref name="exception"/> is a unique violation (23505) of <paramref name="constraint"/>.</summary>
    public static bool IsUniqueViolation(Exception exception, string constraint) =>
        Find(exception) is { SqlState: PostgresErrorCodes.UniqueViolation } pg && pg.ConstraintName == constraint;

    private static PostgresException? Find(Exception exception) => exception switch
    {
        PostgresException pg => pg,
        DbUpdateException { InnerException: { } inner } => Find(inner),
        { InnerException: { } inner } => Find(inner),
        _ => null,
    };
}
