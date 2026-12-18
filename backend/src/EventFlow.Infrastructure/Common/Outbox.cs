using System.Text.Json;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Persistence;

namespace EventFlow.Infrastructure.Common;

/// <summary>Outbox message types (Phases 05–08), delivered by the notification dispatcher (Phase 09).</summary>
public static class OutboxTypes
{
    public const string EventCancelled = "event.cancelled";
    public const string RegistrationCancelled = "registration.cancelled";
    public const string RegistrationPromoted = "registration.promoted";
    public const string ReservationHeld = "reservation.held";
    public const string ReservationConfirmed = "reservation.confirmed";
    public const string ReservationReleased = "reservation.released";
    public const string ReservationExpired = "reservation.expired";
    public const string ReservationCancelled = "reservation.cancelled";
    public const string AllocationHeld = "allocation.held";
    public const string AllocationConfirmed = "allocation.confirmed";
    public const string AllocationReleased = "allocation.released";
    public const string AllocationExpired = "allocation.expired";
    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalDecided = "approval.decided";
    public const string ApprovalReminder = "approval.reminder";
    public const string EventScheduled = "event.scheduled";
    public const string ResourceShortageDetected = "resource.shortage_detected";
    public const string AiProposalReady = "ai.proposal_ready";
    public const string AiProposalInvalid = "ai.proposal_invalid";
    public const string AiVenueShortlistReady = "ai.venue_shortlist_ready";
    public const string AiResourceProposalReady = "ai.resource_proposal_ready";
    public const string AiBudgetAdviceReady = "ai.budget_advice_ready";
    public const string AiRunFailed = "ai.run_failed";
}

internal static class Outbox
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Adds a message to the context; it is saved in the caller's transaction (no ticket codes or secrets).</summary>
    public static OutboxMessage Add(EventFlowDbContext db, string type, object payload, DateTime utcNow) =>
        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = type,
            Payload = JsonSerializer.Serialize(payload, Json),
            OccurredAt = utcNow,
            NextAttemptAt = utcNow,
        }).Entity;
}
