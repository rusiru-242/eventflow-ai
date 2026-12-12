using System.Data.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EventFlow.Infrastructure.Common;

/// <summary>
/// Parameterised SQL whose result rows are read by hand (UPDATE … RETURNING, advisory locks). It runs on the context's
/// connection and joins its open transaction. Parameters are always bound (<c>@p0</c>, <c>@p1</c>, …), never concatenated.
/// </summary>
internal static class RawSql
{
    public static async Task<List<T>> QueryAsync<T>(
        EventFlowDbContext db, string sql, IReadOnlyList<object?> parameters, Func<DbDataReader, T> map, CancellationToken ct)
    {
        await using var command = await CreateAsync(db, sql, parameters, ct);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    public static async Task<T> ScalarAsync<T>(EventFlowDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
    {
        await using var command = await CreateAsync(db, sql, parameters, ct);
        var value = await command.ExecuteScalarAsync(ct);
        return (T)value!;
    }

    /// <summary>Waits for the per-venue advisory lock that the block/reservation trigger also takes (DATABASE_DESIGN.md §4.2).</summary>
    public static Task LockVenueAsync(EventFlowDbContext db, Guid venueId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('eventflow:venue:' || {venueId.ToString()}, 0))", ct);

    private static async Task<DbCommand> CreateAsync(
        EventFlowDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            parameter.Value = parameters[i] ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        return command;
    }
}
