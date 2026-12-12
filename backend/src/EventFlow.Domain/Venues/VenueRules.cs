namespace EventFlow.Domain.Venues;

/// <summary>
/// Who may manage a venue (DATABASE_DESIGN.md Q8): a SystemAdministrator manages every venue; a holder of the
/// manage permission (VenueManager) manages venues assigned to them and venues with no manager. Only a
/// SystemAdministrator (or <c>users.manage</c>) assigns managers; that is checked by the endpoint policy.
/// </summary>
public static class VenueManagementRule
{
    public static bool CanManage(Guid? venueManagerId, Guid userId, bool isSystemAdministrator, bool hasPermission) =>
        isSystemAdministrator || (hasPermission && (venueManagerId is null || venueManagerId == userId));
}

/// <summary>Limits on the time windows accepted by venue endpoints (all half-open <c>[from, to)</c>, UTC).</summary>
public static class VenueWindows
{
    /// <summary>The longest window of an availability calendar.</summary>
    public static readonly TimeSpan MaxAvailability = TimeSpan.FromDays(92);

    /// <summary>The longest window searched for free venues.</summary>
    public static readonly TimeSpan MaxSearch = TimeSpan.FromDays(31);

    /// <summary>The longest single reservation.</summary>
    public static readonly TimeSpan MaxReservation = TimeSpan.FromDays(31);

    /// <summary>The longest single block.</summary>
    public static readonly TimeSpan MaxBlock = TimeSpan.FromDays(366);

    /// <summary>Null when <c>[from, to)</c> is valid; otherwise the reason. <paramref name="notBefore"/> (usually now) is optional.</summary>
    public static string? Validate(DateTime from, DateTime to, TimeSpan maxLength, DateTime? notBefore = null)
    {
        if (from.Kind != DateTimeKind.Utc || to.Kind != DateTimeKind.Utc)
        {
            return "from and to must be UTC.";
        }

        if (to <= from)
        {
            return "to must be after from.";
        }

        if (to - from > maxLength)
        {
            return $"The window may be at most {maxLength.TotalDays:0} days long.";
        }

        if (notBefore is { } earliest && from < earliest)
        {
            return "from must not be in the past.";
        }

        return null;
    }

    /// <summary>True when <c>[from, to)</c> covers <c>[startsAt, endsAt)</c>.</summary>
    public static bool Covers(DateTime from, DateTime to, DateTime startsAt, DateTime endsAt) => from <= startsAt && to >= endsAt;
}
