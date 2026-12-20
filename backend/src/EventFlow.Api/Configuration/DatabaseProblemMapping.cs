using EventFlow.Application.Common;

namespace EventFlow.Api.Configuration;

/// <summary>HTTP status and ProblemDetails <c>type</c>/<c>title</c> for a classified database error.</summary>
public sealed record DatabaseProblem(int Status, string Type, string Title);

/// <summary>
/// Maps database errors to ProblemDetails (docs/DATABASE_DESIGN.md §4.5). Check violations become
/// <c>422 Unprocessable Entity</c>: the request was well-formed, but its content broke a data rule.
/// Append-only and immutability violations are programming errors: <c>500</c>, logged.
/// </summary>
public static class DatabaseProblemMapping
{
    public const string TypePrefix = "urn:eventflow:problems:";

    public static DatabaseProblem? For(DatabaseErrorKind kind) => kind switch
    {
        DatabaseErrorKind.VenueConflict => new(StatusCodes.Status409Conflict, TypePrefix + "venue-conflict",
            "The venue is already reserved for an overlapping period."),
        DatabaseErrorKind.VenueBlocked => new(StatusCodes.Status409Conflict, TypePrefix + "venue-blocked",
            "The venue is blocked during the requested period."),
        DatabaseErrorKind.VenueBlockConflict => new(StatusCodes.Status409Conflict, TypePrefix + "venue-block-conflict",
            "The block overlaps an active reservation."),
        DatabaseErrorKind.Duplicate => new(StatusCodes.Status409Conflict, TypePrefix + "duplicate",
            "A record with the same unique value already exists."),
        DatabaseErrorKind.ConcurrencyConflict => new(StatusCodes.Status409Conflict, TypePrefix + "concurrency-conflict",
            "The record was changed by someone else. Reload it and try again."),
        DatabaseErrorKind.InvalidText => new(StatusCodes.Status400BadRequest, TypePrefix + "validation",
            "The request contains a character that cannot be stored."),
        DatabaseErrorKind.CheckViolation => new(StatusCodes.Status422UnprocessableEntity, TypePrefix + "validation",
            "The data violates a validation rule."),
        DatabaseErrorKind.ForeignKeyViolation => new(StatusCodes.Status422UnprocessableEntity, TypePrefix + "reference-not-found",
            "A referenced record does not exist or is still in use."),
        DatabaseErrorKind.AppendOnlyViolation or DatabaseErrorKind.ImmutableProposalViolation =>
            new(StatusCodes.Status500InternalServerError, TypePrefix + "internal", "An unexpected error occurred."),
        _ => null,
    };
}
