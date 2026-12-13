using EventFlow.Application.Common;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Admin;

/// <summary>
/// GET /budgets (budgets.read_any). The over-limit and blocking-failure filters are the outcome of the rules as they are
/// now, so they are evaluated in memory over every budget matching the other filters, then paged.
/// </summary>
public sealed class BudgetListService(EventFlowDbContext db)
{
    public async Task<PagedResponse<BudgetListItem>> ListAsync(BudgetListQuery filter, PageRequest page, CancellationToken ct)
    {
        var query = from b in db.EventBudgets.AsNoTracking()
                    join e in db.Events on b.EventId equals e.Id
                    select new { Budget = b, e.Title, e.Status };
        if (filter.Status is { } status)
        {
            query = query.Where(x => x.Budget.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{EventService.EscapeLike(filter.Search.Trim())}%";
            query = query.Where(x => EF.Functions.ILike(x.Title, pattern, "\\"));
        }

        var rows = await query.OrderByDescending(x => x.Budget.UpdatedAt).ThenBy(x => x.Budget.Id).ToListAsync(ct);
        var ids = rows.Select(x => x.Budget.Id).ToList();
        var lines = (await db.BudgetItems.AsNoTracking().Where(i => ids.Contains(i.BudgetId) && i.RemovedAt == null)
                .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id).ToListAsync(ct))
            .ToLookup(i => i.BudgetId);
        var rules = await db.BudgetRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);

        var items = rows.Select(x =>
            {
                var snapshot = new BudgetSnapshot(x.Budget.TotalLimit,
                    lines[x.Budget.Id].Select(i => new BudgetLine(i.Id, i.Category, i.Description, i.Amount)).ToList());
                var result = BudgetRuleEngine.Evaluate(rules, snapshot);
                return new BudgetListItem(x.Budget.Id, x.Budget.EventId, x.Title, x.Status, x.Budget.Status,
                    Money.Format(x.Budget.TotalLimit), Money.Format(snapshot.Total), x.Budget.Currency,
                    snapshot.Total > x.Budget.TotalLimit, result.HasBlockingFailures, result.Warnings.Count(), x.Budget.UpdatedAt);
            })
            .Where(i => (filter.OverLimit is null || i.OverLimit == filter.OverLimit) &&
                        (filter.HasBlockingFailures is null || i.HasBlockingFailures == filter.HasBlockingFailures))
            .ToList();
        return PagedResponse<BudgetListItem>.Create(items.Skip(page.Skip).Take(page.PageSize).ToList(), page, items.Count);
    }
}
