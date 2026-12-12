using System.Text.Json;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Persistence;

namespace EventFlow.Infrastructure.Common;

/// <summary>Outbox message types written in Phase 05 and delivered from Phase 09 (notifications).</summary>
public static class OutboxTypes
{
    public const string EventCancelled = "event.cancelled";
    public const string RegistrationCancelled = "registration.cancelled";
    public const string RegistrationPromoted = "registration.promoted";
}

internal static class Outbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Adds a message to the context; it is saved in the caller's transaction (no ticket codes or secrets).</summary>
    public static void Add(EventFlowDbContext db, string type, object payload, DateTime utcNow) =>
        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = type,
            Payload = JsonSerializer.Serialize(payload, Json),
            OccurredAt = utcNow,
            NextAttemptAt = utcNow,
        });
}
