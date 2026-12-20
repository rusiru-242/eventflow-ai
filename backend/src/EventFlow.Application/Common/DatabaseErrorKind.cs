namespace EventFlow.Application.Common;

/// <summary>Database failures the API maps to specific HTTP responses (see docs/DATABASE_DESIGN.md §4.5).</summary>
public enum DatabaseErrorKind
{
    /// <summary>Not a recognised database error.</summary>
    None,

    /// <summary>23P01: an exclusion constraint rejected an overlapping venue reservation or block.</summary>
    VenueConflict,

    /// <summary>EF001: a reservation overlaps a venue block.</summary>
    VenueBlocked,

    /// <summary>EF002: a block overlaps an active reservation.</summary>
    VenueBlockConflict,

    /// <summary>23505: a unique constraint was violated.</summary>
    Duplicate,

    /// <summary>23514: a CHECK constraint was violated.</summary>
    CheckViolation,

    /// <summary>23503: a referenced row does not exist (or is still referenced).</summary>
    ForeignKeyViolation,

    /// <summary>22021/22P05: text the database cannot store (for example a NUL character). A client error, not a server fault.</summary>
    InvalidText,

    /// <summary>Optimistic concurrency (xmin) conflict.</summary>
    ConcurrencyConflict,

    /// <summary>EF003: write to an append-only table. Always a programming error.</summary>
    AppendOnlyViolation,

    /// <summary>EF004: change to an immutable AI proposal. Always a programming error.</summary>
    ImmutableProposalViolation,
}
