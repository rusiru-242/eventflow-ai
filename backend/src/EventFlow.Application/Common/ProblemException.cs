namespace EventFlow.Application.Common;

/// <summary>
/// A business rule rejected the request. The API turns it into ProblemDetails with
/// <c>type = urn:eventflow:problems:{Slug}</c>; <see cref="Extensions"/> become extra members (never secrets).
/// Throwing inside a transaction rolls it back.
/// </summary>
public sealed class ProblemException : Exception
{
    public ProblemException(int status, string slug, string title, IReadOnlyDictionary<string, object?>? extensions = null)
        : base(title)
    {
        Status = status;
        Slug = slug;
        Extensions = extensions ?? new Dictionary<string, object?>();
    }

    public ProblemException()
        : this(500, ProblemTypes.Internal, "An unexpected error occurred.")
    {
    }

    public ProblemException(string message)
        : this(500, ProblemTypes.Internal, message)
    {
    }

    public ProblemException(string message, Exception innerException)
        : base(message, innerException)
    {
        Status = 500;
        Slug = ProblemTypes.Internal;
        Extensions = new Dictionary<string, object?>();
    }

    public int Status { get; }

    public string Slug { get; }

    public IReadOnlyDictionary<string, object?> Extensions { get; }

    public static ProblemException NotFound(string title) => new(404, ProblemTypes.NotFound, title);

    public static ProblemException Forbidden(string title) => new(403, ProblemTypes.Forbidden, title);

    public static ProblemException Conflict(string slug, string title, IReadOnlyDictionary<string, object?>? extensions = null) =>
        new(409, slug, title, extensions);

    public static ProblemException Unprocessable(string slug, string title) => new(422, slug, title);

    public static ProblemException Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new(400, ProblemTypes.Validation, "One or more fields are invalid.",
            new Dictionary<string, object?> { ["errors"] = errors });

    public static ProblemException Validation(string field, string message) =>
        new(400, ProblemTypes.Validation, "One or more fields are invalid.",
            new Dictionary<string, object?> { ["errors"] = new Dictionary<string, string[]> { [field] = [message] } });
}

/// <summary>Problem type slugs (the part after <c>urn:eventflow:problems:</c>). Listed in docs/API_DOCUMENTATION.md.</summary>
public static class ProblemTypes
{
    public const string Internal = "internal";
    public const string NotFound = "not-found";
    public const string Validation = "validation";
    public const string BadRequest = "bad-request";
    public const string Forbidden = "forbidden";

    // AI runs and proposals
    public const string InvalidProposal = "invalid-proposal";
    public const string RunNotActive = "run-not-active";

    // Optimistic concurrency (ETag / If-Match)
    public const string PreconditionFailed = "precondition-failed";
    public const string PreconditionRequired = "precondition-required";

    // Idempotency-Key
    public const string IdempotencyKeyRequired = "idempotency-key-required";
    public const string IdempotencyKeyMismatch = "idempotency-key-mismatch";
    public const string IdempotencyInFlight = "idempotency-in-flight";

    // Events
    public const string InvalidTransition = "invalid-transition";
    public const string TransitionNotAvailable = "transition-not-available";
    public const string TransitionGuardFailed = "transition-guard-failed";
    public const string NotEditable = "not-editable";
    public const string CurrencyNotAllowed = "currency-not-allowed";
    public const string CapacityBelowSold = "capacity-below-sold";
    public const string TicketTypeInUse = "ticket-type-in-use";
    public const string DuplicateName = "duplicate-name";

    // Registrations and waitlist
    public const string SoldOut = "sold-out";
    public const string SalesClosed = "sales-closed";
    public const string AlreadyRegistered = "already-registered";
    public const string AlreadyWaitlisted = "already-waitlisted";
    public const string WaitlistNotAvailable = "waitlist-not-available";
    public const string OwnEvent = "own-event";
    public const string RegistrationClosed = "registration-closed";
    public const string NotCancellable = "not-cancellable";

    // Tickets and check-in
    public const string InvalidTicket = "invalid-ticket";
    public const string WrongEvent = "wrong-event";
    public const string TicketNotValid = "ticket-not-valid";
    public const string CheckInWindowClosed = "check-in-window-closed";
    public const string DuplicateCheckIn = "duplicate-check-in";

    // Venues, features and blocks
    public const string DuplicateCode = "duplicate-code";
    public const string FeatureInUse = "feature-in-use";
    public const string VenueInUse = "venue-in-use";
    public const string NotAVenueManager = "not-a-venue-manager";
    public const string BlockOverlap = "block-overlap";
    public const string VenueBlockConflict = "venue-block-conflict";

    // Reservations
    public const string VenueConflict = "venue-conflict";
    public const string VenueBlocked = "venue-blocked";
    public const string VenueInactive = "venue-inactive";
    public const string CapacityTooSmall = "capacity-too-small";
    public const string EventNotReservable = "event-not-reservable";
    public const string WindowDoesNotCoverEvent = "window-does-not-cover-event";
    public const string ReservationExists = "reservation-exists";
    public const string HoldExpired = "hold-expired";
    public const string InvalidState = "invalid-state";
    public const string HoldExtensionLimit = "hold-extension-limit";

    // Equipment catalogue and stock
    public const string DuplicateSku = "duplicate-sku";
    public const string DuplicateSerialNumber = "duplicate-serial-number";
    public const string CategoryInUse = "category-in-use";
    public const string EquipmentInUse = "equipment-in-use";
    public const string EquipmentInactive = "equipment-inactive";
    public const string EquipmentSerialized = "equipment-serialized";
    public const string EquipmentNotSerialized = "equipment-not-serialized";
    public const string StockBelowZero = "stock-below-zero";
    public const string InvalidUnitStatus = "invalid-unit-status";

    // Allocations and movements
    public const string InsufficientStock = "insufficient-stock";
    public const string WindowOutsideReservation = "window-outside-reservation";
    public const string EquipmentOutstanding = "equipment-outstanding";
    public const string UnitNotAvailable = "unit-not-available";
    public const string UnitNotCheckedOut = "unit-not-checked-out";
    public const string MovementExceedsAllocation = "movement-exceeds-allocation";

    // Budgets and budget rules
    public const string BudgetExists = "budget-exists";
    public const string BudgetLocked = "budget-locked";
    public const string ExpensesNotAllowed = "expenses-not-allowed";
    public const string InvalidRuleParameters = "invalid-rule-parameters";

    // Approvals and scheduling
    public const string InvalidCondition = "invalid-condition";
    public const string NoApprovalPolicy = "no-approval-policy";
    public const string NotReadyForApproval = "not-ready-for-approval";
    public const string NotReadyToSchedule = "not-ready-to-schedule";
    public const string ApprovalClosed = "approval-closed";
    public const string AlreadyDecided = "already-decided";
    public const string SelfApproval = "self-approval";

    // AI (contract v1, Phase 10): every AI endpoint except planning requests until Phases 13–17.
    public const string AiNotEnabled = "ai-not-enabled";
    public const string NoCandidates = "no-candidates";
    public const string StaleFix = "stale-fix";
    public const string AiEventCap = "ai-event-cap";
    public const string EmailTaken = "email-taken";
    public const string EmailNotConfigured = "email-not-configured";
}
