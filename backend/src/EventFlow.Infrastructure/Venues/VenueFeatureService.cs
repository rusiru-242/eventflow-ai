using EventFlow.Application.Common;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Venues;

public sealed record VenueFeatureCommand(string Code, string Name);

/// <summary>
/// Venue features (reference data shared by all venues). Holders of venues.manage create and rename them and delete
/// unused ones; deleting a feature that venues still use is reserved to a SystemAdministrator (409 feature-in-use).
/// </summary>
public sealed class VenueFeatureService(EventFlowDbContext db, VenueAccess access)
{
    public async Task<IReadOnlyList<VenueFeatureResponse>> ListAsync(CancellationToken ct) =>
        await db.VenueFeatures.AsNoTracking().OrderBy(f => f.Code)
            .Select(f => new VenueFeatureResponse(f.Id, f.Code, f.Name, db.VenueFeatureLinks.Count(l => l.FeatureId == f.Id)))
            .ToListAsync(ct);

    public async Task<VenueFeatureResponse> CreateAsync(VenueFeatureCommand command, CancellationToken ct)
    {
        var feature = new VenueFeature { Code = command.Code.Trim().ToUpperInvariant(), Name = command.Name.Trim() };
        db.VenueFeatures.Add(feature);
        await SaveAsync(ct);
        return new VenueFeatureResponse(feature.Id, feature.Code, feature.Name, 0);
    }

    public async Task<VenueFeatureResponse> UpdateAsync(Guid id, VenueFeatureCommand command, CancellationToken ct)
    {
        var feature = await db.VenueFeatures.FirstOrDefaultAsync(f => f.Id == id, ct)
                      ?? throw ProblemException.NotFound("The feature does not exist.");
        feature.Code = command.Code.Trim().ToUpperInvariant();
        feature.Name = command.Name.Trim();
        await SaveAsync(ct);
        return new VenueFeatureResponse(feature.Id, feature.Code, feature.Name,
            await db.VenueFeatureLinks.CountAsync(l => l.FeatureId == id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var feature = await db.VenueFeatures.FirstOrDefaultAsync(f => f.Id == id, ct)
                      ?? throw ProblemException.NotFound("The feature does not exist.");
        var inUse = await db.VenueFeatureLinks.CountAsync(l => l.FeatureId == id, ct);
        if (inUse > 0 && !access.IsSystemAdministrator)
        {
            throw ProblemException.Conflict(ProblemTypes.FeatureInUse,
                "Venues still use this feature. Only a system administrator can delete it.",
                new Dictionary<string, object?> { ["venueCount"] = inUse });
        }

        db.VenueFeatures.Remove(feature); // the links go with it (ON DELETE CASCADE)
        await db.SaveChangesAsync(ct);
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_venue_features_code"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateCode, "Another feature already uses this code.");
        }
    }
}
