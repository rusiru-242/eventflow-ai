using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// Reports outbox delivery: Degraded while dead-letter messages exist (attempts exhausted, processed_at still null), so
/// an operator looks at <c>outbox_messages.last_error</c>. The counts go to the health report data, never to clients
/// (the health endpoints return the overall status only).
/// </summary>
public sealed class OutboxHealth(IServiceScopeFactory scopes, IOptions<NotificationOptions> options) : IHealthCheck
{
    public const string Name = "outbox";

    public static Task<int> DeadLettersAsync(EventFlowDbContext db, int maxAttempts, CancellationToken ct) =>
        db.OutboxMessages.AsNoTracking().CountAsync(m => m.ProcessedAt == null && m.Attempts >= maxAttempts, ct);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
            var dead = await DeadLettersAsync(db, options.Value.MaxAttempts, cancellationToken);
            var data = new Dictionary<string, object> { ["deadLetters"] = dead };
            return dead == 0
                ? HealthCheckResult.Healthy(data: data)
                : HealthCheckResult.Degraded($"{dead} outbox messages could not be delivered.", data: data);
        }
#pragma warning disable CA1031 // A health check reports failures; it must not throw. The database check reports the outage.
        catch (Exception)
#pragma warning restore CA1031
        {
            return HealthCheckResult.Degraded("The outbox could not be read.");
        }
    }
}
