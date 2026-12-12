using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Events;

public sealed record EventCategoryCommand(string Name, string? Slug, bool IsActive);

/// <summary>Event categories. Anyone may list the active ones; <c>event_categories.manage</c> creates and edits.</summary>
public sealed class EventCategoryService(EventFlowDbContext db)
{
    public async Task<IReadOnlyList<EventCategoryResponse>> ListAsync(bool includeInactive, CancellationToken ct) =>
        await db.EventCategories.AsNoTracking().Where(c => includeInactive || c.IsActive).OrderBy(c => c.Name)
            .Select(c => new EventCategoryResponse(c.Id, c.Name, c.Slug, c.IsActive)).ToListAsync(ct);

    public async Task<EventCategoryResponse> CreateAsync(EventCategoryCommand command, CancellationToken ct)
    {
        var category = new EventCategory
        {
            Name = command.Name.Trim(),
            Slug = SlugFor(command),
            IsActive = command.IsActive,
        };
        db.EventCategories.Add(category);
        await SaveAsync(ct);
        return ToResponse(category);
    }

    public async Task<EventCategoryResponse> UpdateAsync(Guid id, EventCategoryCommand command, CancellationToken ct)
    {
        var category = await db.EventCategories.FirstOrDefaultAsync(c => c.Id == id, ct)
                       ?? throw ProblemException.NotFound("The category does not exist.");
        category.Name = command.Name.Trim();
        category.Slug = SlugFor(command);
        category.IsActive = command.IsActive;
        await SaveAsync(ct);
        return ToResponse(category);
    }

    private static string SlugFor(EventCategoryCommand command) =>
        string.IsNullOrWhiteSpace(command.Slug) ? SlugGenerator.From(command.Name, "category", 100) : command.Slug.Trim();

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_event_categories_name"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateName, "A category with this name already exists.");
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_event_categories_slug"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateName, "A category with this slug already exists.");
        }
    }

    private static EventCategoryResponse ToResponse(EventCategory c) => new(c.Id, c.Name, c.Slug, c.IsActive);
}
