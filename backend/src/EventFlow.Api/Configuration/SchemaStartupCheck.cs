using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Api.Configuration;

/// <summary>
/// Production: the API never applies migrations (docs/NEON_SETUP.md); it checks, before it starts listening, that the schema is there and
/// current, and otherwise stops with a message that says what to do. The platform then shows the failed start instead of an API that
/// answers 500 to everything. Waits a little for a database that is waking up (a serverless database can need several seconds).
/// Switch: <c>Startup:RequireCurrentSchema</c> (default true in Production, false elsewhere).
/// </summary>
internal sealed partial class SchemaStartupCheck(IServiceScopeFactory scopes, ILogger<SchemaStartupCheck> logger) : IHostedService
{
    public const int Attempts = 6;
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        string? last = null;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
                var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                if (pending.Count == 0)
                {
                    LogOk(logger);
                    return;
                }

                throw new InvalidOperationException(
                    $"The database schema is missing or out of date: {pending.Count} migration(s) are not applied (next: {pending[0]}). " +
                    "The API never applies migrations. Apply the schema first (scripts/db/neon-setup.ps1 or docs/db/migrations.sql, then the privileges), then redeploy. See docs/DEPLOYMENT.md step 1.");
            }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith("The database schema", StringComparison.Ordinal))
            {
                throw; // a definite answer: waiting will not help
            }
#pragma warning disable CA1031 // Any other failure is "cannot reach the database yet".
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                last = ex.GetType().Name;
                LogWaiting(logger, attempt, Attempts, last);
                if (attempt < Attempts)
                {
                    await Task.Delay(Wait, cancellationToken);
                }
            }
        }

        throw new InvalidOperationException(
            $"The database cannot be reached or read at start-up ({last}). Check ConnectionStrings__DefaultConnection (the runtime role) and that the schema was applied (docs/DEPLOYMENT.md step 1).");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;


    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is current.")]
    private static partial void LogOk(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Start-up schema check {Attempt}/{Attempts} could not read the database ({Reason}); waiting.")]
    private static partial void LogWaiting(ILogger logger, int attempt, int attempts, string reason);
}
