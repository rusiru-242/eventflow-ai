using System.Globalization;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Budgeting;

/// <summary>
/// Event budgets: the limit, the lines (items), resource-cost suggestions, expenses and the rule evaluation.
/// <para>
/// <b>Access.</b> Read: the event's organizer with <c>budgets.manage_own</c>, <c>budgets.read_any</c> or
/// <c>budgets.manage_any</c>; anyone else gets 404. Write: the organizer with <c>budgets.manage_own</c> or
/// <c>budgets.manage_any</c>; readers who may not write get 403.
/// </para>
/// <para>
/// <b>Editing.</b> The limit and the lines change only while the budget is Draft (409 <c>budget-locked</c> once the event is
/// scheduled) and the event is not under review, approved or closed (409 <c>not-editable</c>): a reviewer decides on the
/// figures that were submitted. Lines are never deleted (the app role has no DELETE on budget_items): removing one marks
/// it removed and it stops counting. Expenses are actuals and are recorded once the event is Scheduled, Published or Completed.
/// </para>
/// <para><b>Lock order</b> (<see cref="LockOrder"/>): the event row, then the budget row.</para>
/// </summary>
public sealed class BudgetService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit, PlatformSettings settings, TimeProvider timeProvider)
{
    public const int RecentExpenses = 20;

    /// <summary>Event states in which the budget is frozen for review or closed.</summary>
    public static readonly IReadOnlySet<EventStatus> FrozenStatuses = new HashSet<EventStatus>
    {
        EventStatus.UnderReview, EventStatus.Approved, EventStatus.Completed, EventStatus.Cancelled, EventStatus.Rejected,
    };

    /// <summary>Expenses are actuals: they are recorded once the event is scheduled.</summary>
    public static readonly IReadOnlySet<EventStatus> ExpenseStatuses = new HashSet<EventStatus>
    {
        EventStatus.Scheduled, EventStatus.Published, EventStatus.Completed,
    };

    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    // ---- Budget ---------------------------------------------------------------------------------------------

    public async Task<BudgetResponse> GetAsync(Guid eventId, CancellationToken ct)
    {
        await ReadableEventAsync(eventId, ct);
        var budget = await FindBudgetAsync(eventId, ct);
        return await ToResponseAsync(budget, ct);
    }

    public async Task<BudgetResponse> CreateAsync(Guid eventId, decimal totalLimit, CancellationToken ct)
    {
        await WritableEventAsync(eventId, ct);
        var currency = await settings.DefaultCurrencyAsync(ct);
        var actorId = UserId;
        var budget = await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await LoadEventAsync(eventId, c);
            EnsureEventOpen(ev);
            if (await db.EventBudgets.AnyAsync(b => b.EventId == eventId, c))
            {
                throw ProblemException.Conflict(ProblemTypes.BudgetExists, "The event already has a budget. Change its limit with PUT.");
            }

            var created = new EventBudget { EventId = eventId, Currency = currency, TotalLimit = totalLimit };
            db.EventBudgets.Add(created);
            audit.Add(BudgetAuditActions.BudgetCreated, BudgetAuditActions.BudgetEntity, created.Id.ToString(), actorId,
                new { eventId, totalLimit = Money.Format(totalLimit), currency });
            await db.SaveChangesAsync(c);
            return created;
        }, ct);
        return await ToResponseAsync(budget, ct);
    }

    public async Task<BudgetResponse> UpdateLimitAsync(Guid eventId, decimal totalLimit, uint version, CancellationToken ct)
    {
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        var budget = await db.InTransactionAsync(async c =>
        {
            var (_, current) = await LockForEditAsync(eventId, c);
            if (current.RowVersion != version)
            {
                throw Stale("budget");
            }

            var previous = current.TotalLimit;
            current.TotalLimit = totalLimit;
            audit.Add(BudgetAuditActions.LimitChanged, BudgetAuditActions.BudgetEntity, current.Id.ToString(), actorId,
                new { eventId, from = Money.Format(previous), to = Money.Format(totalLimit) });
            await db.SaveChangesAsync(c);
            return current;
        }, ct);
        return await ToResponseAsync(budget, ct);
    }

    // ---- Items ----------------------------------------------------------------------------------------------

    /// <param name="inTransaction">Runs inside the same transaction (budget row locked), before it is saved: a last check that may throw, and extra audit rows that must not be lost.</param>
    public async Task<BudgetItemResponse> AddItemAsync(Guid eventId, BudgetItemCommand command, CancellationToken ct, Func<CancellationToken, Task>? inTransaction = null)
    {
        var amount = Amount(command);
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        return await db.InTransactionAsync(async c =>
        {
            var (_, budget) = await LockForEditAsync(eventId, c);
            var item = new BudgetItem
            {
                BudgetId = budget.Id, Category = command.Category, Description = command.Description.Trim(), Quantity = command.Quantity,
                UnitCost = command.UnitCost, Amount = amount, Source = BudgetItemSource.Manual,
            };
            db.BudgetItems.Add(item);
            audit.Add(BudgetAuditActions.ItemAdded, BudgetAuditActions.ItemEntity, item.Id.ToString(), actorId,
                new { eventId, budgetId = budget.Id, category = item.Category.ToString(), amount = Money.Format(amount) });
            if (inTransaction is not null)
            {
                await inTransaction(c);
            }

            await db.SaveChangesAsync(c);
            return ToResponse(item);
        }, ct);
    }

    public async Task<BudgetItemResponse> UpdateItemAsync(Guid eventId, Guid itemId, BudgetItemCommand command, uint version, CancellationToken ct, Func<CancellationToken, Task>? inTransaction = null)
    {
        var amount = Amount(command);
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        return await db.InTransactionAsync(async c =>
        {
            var (_, budget) = await LockForEditAsync(eventId, c);
            var item = await ActiveItemAsync(budget.Id, itemId, c);
            if (item.RowVersion != version)
            {
                throw Stale("budget item");
            }

            var before = new { category = item.Category.ToString(), amount = Money.Format(item.Amount) };
            item.Category = command.Category;
            item.Description = command.Description.Trim();
            item.Quantity = command.Quantity;
            item.UnitCost = command.UnitCost;
            item.Amount = amount;
            audit.Add(BudgetAuditActions.ItemChanged, BudgetAuditActions.ItemEntity, item.Id.ToString(), actorId,
                new { eventId, budgetId = budget.Id, from = before, to = new { category = item.Category.ToString(), amount = Money.Format(amount) } });
            if (inTransaction is not null)
            {
                await inTransaction(c);
            }

            await db.SaveChangesAsync(c);
            return ToResponse(item);
        }, ct);
    }

    /// <summary>Marks a line removed (Draft budgets only). If-Match is optional.</summary>
    public async Task RemoveItemAsync(Guid eventId, Guid itemId, uint? version, CancellationToken ct)
    {
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        await db.InTransactionAsync(async c =>
        {
            var (_, budget) = await LockForEditAsync(eventId, c);
            var item = await ActiveItemAsync(budget.Id, itemId, c);
            if (version is { } expected && item.RowVersion != expected)
            {
                throw Stale("budget item");
            }

            item.RemovedAt = timeProvider.GetUtcNow().UtcDateTime;
            item.RemovedBy = actorId;
            audit.Add(BudgetAuditActions.ItemRemoved, BudgetAuditActions.ItemEntity, item.Id.ToString(), actorId,
                new { eventId, budgetId = budget.Id, category = item.Category.ToString(), amount = Money.Format(item.Amount) });
            await db.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    // ---- Suggestions ----------------------------------------------------------------------------------------

    public async Task<BudgetSuggestionsResponse> SuggestionsAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await ReadableEventAsync(eventId, ct);
        var budget = await FindBudgetAsync(eventId, ct);
        var suggestions = await BuildSuggestionsAsync(ev, budget.Id, timeProvider.GetUtcNow().UtcDateTime, ct);
        return new BudgetSuggestionsResponse(budget.Currency, suggestions);
    }

    /// <summary>
    /// Turns suggestions into Manual lines with the unit cost as it is now (a snapshot: later rate changes do not alter
    /// the budget). Accepting a suggestion again updates the line created from it (Draft budgets only).
    /// </summary>
    public async Task<BudgetResponse> AcceptSuggestionsAsync(Guid eventId, IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        var wanted = keys.Distinct(StringComparer.Ordinal).ToList();
        var budget = await db.InTransactionAsync(async c =>
        {
            var (ev, current) = await LockForEditAsync(eventId, c);
            var suggestions = await BuildSuggestionsAsync(ev, current.Id, timeProvider.GetUtcNow().UtcDateTime, c);
            var byKey = suggestions.ToDictionary(s => s.Key, StringComparer.Ordinal);
            var unknown = wanted.Where(k => !byKey.ContainsKey(k)).ToList();
            if (unknown.Count > 0)
            {
                throw ProblemException.Validation("keys", "Unknown or no longer available suggestion(s): " + string.Join(", ", unknown) + ".");
            }

            var existing = await db.BudgetItems
                .Where(i => i.BudgetId == current.Id && i.RemovedAt == null && i.SourceRef != null && wanted.Contains(i.SourceRef))
                .ToDictionaryAsync(i => i.SourceRef!, StringComparer.Ordinal, c);
            var created = new List<Guid>();
            var updated = new List<Guid>();
            foreach (var key in wanted)
            {
                var suggestion = byKey[key];
                var unitCost = decimal.Parse(suggestion.UnitCost, CultureInfo.InvariantCulture);
                var amount = MoneyMath.LineAmount(suggestion.Quantity, unitCost);
                if (existing.TryGetValue(key, out var item))
                {
                    item.Category = suggestion.Category;
                    item.Description = suggestion.Description;
                    item.Quantity = suggestion.Quantity;
                    item.UnitCost = unitCost;
                    item.Amount = amount;
                    updated.Add(item.Id);
                }
                else
                {
                    var line = new BudgetItem
                    {
                        BudgetId = current.Id, Category = suggestion.Category, Description = suggestion.Description,
                        Quantity = suggestion.Quantity, UnitCost = unitCost, Amount = amount, Source = BudgetItemSource.Manual, SourceRef = key,
                    };
                    db.BudgetItems.Add(line);
                    created.Add(line.Id);
                }
            }

            audit.Add(BudgetAuditActions.SuggestionsAccepted, BudgetAuditActions.BudgetEntity, current.Id.ToString(), actorId,
                new { eventId, keys = wanted, created, updated });
            await db.SaveChangesAsync(c);
            return current;
        }, ct);
        return await ToResponseAsync(budget, ct);
    }

    // ---- Evaluation -----------------------------------------------------------------------------------------

    public async Task<BudgetEvaluationResponse> EvaluateAsync(Guid eventId, CancellationToken ct)
    {
        await ReadableEventAsync(eventId, ct);
        var budget = await FindBudgetAsync(eventId, ct);
        var lines = await ActiveLinesAsync(db, budget.Id, ct);
        return await EvaluateAsync(db, budget, lines, timeProvider.GetUtcNow().UtcDateTime, ct);
    }

    // ---- Expenses -------------------------------------------------------------------------------------------

    public async Task<ExpenseResponse> RecordExpenseAsync(Guid eventId, ExpenseCommand command, CancellationToken ct)
    {
        await WritableEventAsync(eventId, ct);
        var actorId = UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await LoadEventAsync(eventId, c);
            if (!ExpenseStatuses.Contains(ev.Status))
            {
                throw ProblemException.Conflict(ProblemTypes.ExpensesNotAllowed,
                    $"Expenses are recorded once the event is Scheduled, Published or Completed; it is {ev.Status}.",
                    new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
            }

            var budget = await db.EventBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.EventId == eventId, c)
                         ?? throw ProblemException.NotFound("The event has no budget.");
            BudgetCategory? category = null;
            if (command.BudgetItemId is { } itemId)
            {
                category = await db.BudgetItems.AsNoTracking()
                               .Where(i => i.Id == itemId && i.BudgetId == budget.Id && i.RemovedAt == null)
                               .Select(i => (BudgetCategory?)i.Category).FirstOrDefaultAsync(c)
                           ?? throw ProblemException.Validation("budgetItemId", "The budget item is not a line of this budget.");
            }

            var expense = new Expense
            {
                BudgetId = budget.Id, BudgetItemId = command.BudgetItemId, Amount = command.Amount, IncurredAt = command.IncurredAt,
                Description = command.Description.Trim(), RecordedBy = actorId,
            };
            db.Expenses.Add(expense);
            audit.Add(BudgetAuditActions.ExpenseRecorded, BudgetAuditActions.ExpenseEntity, expense.Id.ToString(), actorId,
                new { eventId, budgetId = budget.Id, expense.BudgetItemId, amount = Money.Format(expense.Amount), budget.Currency });
            await db.SaveChangesAsync(c);
            return ToResponse(expense, category, budget.Currency);
        }, ct);
    }

    public async Task<PagedResponse<ExpenseResponse>> ListExpensesAsync(Guid eventId, PageRequest page, CancellationToken ct)
    {
        await ReadableEventAsync(eventId, ct);
        var budget = await FindBudgetAsync(eventId, ct);
        var query = db.Expenses.AsNoTracking().Where(x => x.BudgetId == budget.Id);
        var total = await query.CountAsync(ct);
        var rows = await ExpensePage(query.OrderByDescending(x => x.IncurredAt).ThenBy(x => x.Id).Skip(page.Skip).Take(page.PageSize))
            .ToListAsync(ct);
        return PagedResponse<ExpenseResponse>.Create(rows.Select(r => ToResponse(r.Expense, r.Category, budget.Currency)).ToList(), page, total);
    }

    // ---- Shared with approvals and scheduling ---------------------------------------------------------------

    /// <summary>The active (not removed) lines of a budget as the rule engine sees them.</summary>
    internal static async Task<IReadOnlyList<BudgetLine>> ActiveLinesAsync(EventFlowDbContext db, Guid budgetId, CancellationToken ct) =>
        await db.BudgetItems.AsNoTracking().Where(i => i.BudgetId == budgetId && i.RemovedAt == null)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new BudgetLine(i.Id, i.Category, i.Description, i.Amount)).ToListAsync(ct);

    /// <summary>Runs the active rules against the lines.</summary>
    internal static async Task<BudgetEvaluationResponse> EvaluateAsync(
        EventFlowDbContext db, EventBudget budget, IReadOnlyList<BudgetLine> lines, DateTime now, CancellationToken ct)
    {
        var rules = await db.BudgetRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        var snapshot = new BudgetSnapshot(budget.TotalLimit, lines);
        var evaluation = BudgetRuleEngine.Evaluate(rules, snapshot);
        return new BudgetEvaluationResponse(Money.Format(snapshot.Total), Money.Format(budget.TotalLimit), budget.Currency,
            evaluation.HasBlockingFailures, evaluation.Warnings.Count(), evaluation.Results.Select(ToResponse).ToList(), now);
    }

    internal static RuleResultResponse ToResponse(RuleResult r) =>
        new(r.RuleCode, r.RuleName, r.RuleType, r.Severity, r.Passed, r.Message, r.Details);

    /// <summary>Locks the budget row of an event (lock order step after the event row and resources).</summary>
    internal static Task LockBudgetAsync(EventFlowDbContext db, Guid eventId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM event_budgets WHERE event_id = {eventId} FOR UPDATE", ct);

    // ---- Helpers --------------------------------------------------------------------------------------------

    private async Task<BudgetResponse> ToResponseAsync(EventBudget budget, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var items = await db.BudgetItems.AsNoTracking().Where(i => i.BudgetId == budget.Id)
            .OrderBy(i => i.Category).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id).ToListAsync(ct);
        var active = items.Where(i => i.RemovedAt is null).ToList();
        var categoryOf = items.ToDictionary(i => i.Id, i => i.Category);

        var sums = await db.Expenses.AsNoTracking().Where(x => x.BudgetId == budget.Id)
            .GroupBy(x => x.BudgetItemId)
            .Select(g => new { ItemId = g.Key, Sum = g.Sum(x => x.Amount), Count = g.Count() })
            .ToListAsync(ct);
        var actualByCategory = sums.Where(s => s.ItemId is not null)
            .GroupBy(s => categoryOf[s.ItemId!.Value])
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Sum));
        var unassigned = sums.Where(s => s.ItemId is null).Sum(s => s.Sum);
        var actual = sums.Sum(s => s.Sum);
        var planned = active.Sum(i => i.Amount);

        var categories = Enum.GetValues<BudgetCategory>().Select(c =>
        {
            var p = active.Where(i => i.Category == c).Sum(i => i.Amount);
            var a = actualByCategory.GetValueOrDefault(c);
            return new CategoryTotal(c, Money.Format(p), Money.Format(a), Money.Format(p - a));
        }).ToList();

        var recent = await ExpensePage(db.Expenses.AsNoTracking().Where(x => x.BudgetId == budget.Id)
                .OrderByDescending(x => x.IncurredAt).ThenBy(x => x.Id).Take(RecentExpenses))
            .ToListAsync(ct);
        var lines = active.Select(i => new BudgetLine(i.Id, i.Category, i.Description, i.Amount)).ToList();
        var evaluation = await EvaluateAsync(db, budget, lines, now, ct);

        return new BudgetResponse(
            budget.Id, budget.EventId, budget.Currency, Money.Format(budget.TotalLimit), budget.Status, budget.LockedAt, budget.LockedBy,
            Money.Format(planned), Money.Format(actual), Money.Format(planned - actual), Money.Format(budget.TotalLimit - planned),
            Money.Format(unassigned), active.Select(ToResponse).ToList(), categories, sums.Sum(s => s.Count),
            recent.Select(r => ToResponse(r.Expense, r.Category, budget.Currency)).ToList(), evaluation, budget.CreatedAt, budget.UpdatedAt,
            budget.RowVersion.ToString(CultureInfo.InvariantCulture));
    }

    private sealed record ExpenseRow(Expense Expense, BudgetCategory? Category);

    private IQueryable<ExpenseRow> ExpensePage(IQueryable<Expense> query) =>
        from x in query
        join i in db.BudgetItems on x.BudgetItemId equals i.Id into items
        from i in items.DefaultIfEmpty()
        select new ExpenseRow(x, i == null ? null : i.Category);

    private async Task<List<BudgetSuggestion>> BuildSuggestionsAsync(Event ev, Guid budgetId, DateTime now, CancellationToken ct)
    {
        var reservations = await (
                from r in db.VenueReservations.AsNoTracking()
                where r.EventId == ev.Id && (r.Status == BookingStatus.Confirmed || (r.Status == BookingStatus.Held && r.HoldExpiresAt > now))
                join v in db.Venues.IgnoreQueryFilters() on r.VenueId equals v.Id
                orderby r.CreatedAt, r.Id
                select new { r.Id, r.Price, v.Name, r.During })
            .ToListAsync(ct);
        var allocations = await (
                from a in db.ResourceAllocations.AsNoTracking()
                where a.EventId == ev.Id && (a.Status == BookingStatus.Confirmed || (a.Status == BookingStatus.Held && a.HoldExpiresAt > now))
                join q in db.Equipment.IgnoreQueryFilters() on a.EquipmentId equals q.Id
                orderby q.Name, a.Id
                select new { a.Id, a.Quantity, a.During, q.Name, q.DailyRate })
            .ToListAsync(ct);

        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(ev.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
        var raw = new List<(string Key, BudgetCategory Category, string Description, decimal Quantity, decimal UnitCost)>();
        raw.AddRange(reservations.Select(r => ($"reservation:{r.Id}", BudgetCategory.Venue, Truncate($"Venue: {r.Name}"), 1m, r.Price)));
        foreach (var a in allocations)
        {
            var cost = EquipmentCost.Estimate(a.DailyRate, a.Quantity, a.During.Start, a.During.End, zone);
            var days = cost.Days.ToString(CultureInfo.InvariantCulture);
            raw.Add(($"allocation:{a.Id}", BudgetCategory.Equipment,
                Truncate($"Equipment: {a.Name} ({a.Quantity.ToString(CultureInfo.InvariantCulture)} × {days} day{(cost.Days == 1 ? "" : "s")})"),
                (decimal)a.Quantity * cost.Days, a.DailyRate));
        }

        var keys = raw.Select(r => r.Key).ToList();
        var existing = await db.BudgetItems.AsNoTracking()
            .Where(i => i.BudgetId == budgetId && i.RemovedAt == null && i.SourceRef != null && keys.Contains(i.SourceRef))
            .ToDictionaryAsync(i => i.SourceRef!, StringComparer.Ordinal, ct);
        return raw.Select(r =>
        {
            var amount = MoneyMath.LineAmount(r.Quantity, r.UnitCost);
            var line = existing.GetValueOrDefault(r.Key);
            var upToDate = line is not null && line.Quantity == r.Quantity && line.UnitCost == r.UnitCost && line.Category == r.Category;
            return new BudgetSuggestion(r.Key, r.Category, r.Description, r.Quantity, Money.Format(r.UnitCost), Money.Format(amount),
                line?.Id, line is null ? null : Money.Format(line.Amount), upToDate);
        }).ToList();
    }

    private static string Truncate(string text) => text.Length <= BudgetRulesLimits.MaxDescription ? text : text[..BudgetRulesLimits.MaxDescription];

    /// <summary>Locks the event row, then the budget row, and checks that the budget may change. Returns both, tracked.</summary>
    private async Task<(Event Event, EventBudget Budget)> LockForEditAsync(Guid eventId, CancellationToken ct)
    {
        await LockOrder.LockEventAsync(db, eventId, ct);
        var ev = await LoadEventAsync(eventId, ct);
        await LockBudgetAsync(db, eventId, ct);
        var budget = await db.EventBudgets.FirstOrDefaultAsync(b => b.EventId == eventId, ct)
                     ?? throw ProblemException.NotFound("The event has no budget.");
        if (budget.Status == BudgetStatus.Locked)
        {
            throw ProblemException.Conflict(ProblemTypes.BudgetLocked, "The budget is locked: the event has been scheduled.",
                new Dictionary<string, object?> { ["lockedAt"] = budget.LockedAt });
        }

        EnsureEventOpen(ev);
        return (ev, budget);
    }

    private static void EnsureEventOpen(Event ev)
    {
        if (FrozenStatuses.Contains(ev.Status))
        {
            throw ProblemException.Conflict(ProblemTypes.NotEditable,
                ev.Status is EventStatus.UnderReview or EventStatus.Approved
                    ? $"The budget cannot change while the event is {ev.Status}: the reviewers decide on the submitted figures."
                    : $"The budget cannot change: the event is {ev.Status}.",
                new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
        }
    }

    private async Task<Event> LoadEventAsync(Guid eventId, CancellationToken ct) =>
        await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct)
        ?? throw ProblemException.NotFound("The event does not exist.");

    private async Task<BudgetItem> ActiveItemAsync(Guid budgetId, Guid itemId, CancellationToken ct) =>
        await db.BudgetItems.FirstOrDefaultAsync(i => i.Id == itemId && i.BudgetId == budgetId && i.RemovedAt == null, ct)
        ?? throw ProblemException.NotFound("The budget item does not exist.");

    private async Task<EventBudget> FindBudgetAsync(Guid eventId, CancellationToken ct) =>
        await db.EventBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.EventId == eventId, ct)
        ?? throw ProblemException.NotFound("The event has no budget.");

    /// <summary>The event if the caller may read its budget; 404 otherwise.</summary>
    internal async Task<Event> ReadableEventAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await LoadEventAsync(eventId, ct);
        if (!CanRead(ev.OrganizerId))
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        return ev;
    }

    /// <summary>The event if the caller may change its budget; 403 for readers who may not, 404 for everyone else.</summary>
    private async Task<Event> WritableEventAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await LoadEventAsync(eventId, ct);
        if (CanWrite(ev.OrganizerId))
        {
            return ev;
        }

        throw CanRead(ev.OrganizerId)
            ? ProblemException.Forbidden("You may view this budget but not change it.")
            : ProblemException.NotFound("The event does not exist.");
    }

    private bool CanRead(Guid organizerId) =>
        CanWrite(organizerId) || currentUser.HasPermission(Permissions.Budgets.ReadAny);

    private bool CanWrite(Guid organizerId) =>
        (organizerId == currentUser.UserId && currentUser.HasPermission(Permissions.Budgets.ManageOwn))
        || currentUser.HasPermission(Permissions.Budgets.ManageAny);

    private static decimal Amount(BudgetItemCommand command)
    {
        var amount = MoneyMath.LineAmount(command.Quantity, command.UnitCost);
        return amount <= MoneyMath.MaxAmount
            ? amount
            : throw ProblemException.Validation("quantity", "quantity × unitCost is larger than the largest amount a budget line can hold.");
    }

    private static ProblemException Stale(string what) =>
        new(412, ProblemTypes.PreconditionFailed, $"The {what} was changed by someone else. Reload it and try again.");

    internal static BudgetItemResponse ToResponse(BudgetItem i) => new(
        i.Id, i.Category, i.Description, i.Quantity, Money.Format(i.UnitCost), Money.Format(i.Amount), i.Source, i.SourceRef,
        i.CreatedAt, i.UpdatedAt, i.RowVersion.ToString(CultureInfo.InvariantCulture));

    private static ExpenseResponse ToResponse(Expense x, BudgetCategory? category, string currency) => new(
        x.Id, x.BudgetItemId, category, Money.Format(x.Amount), currency, x.IncurredAt, x.Description, x.RecordedBy, x.CreatedAt);
}

/// <summary>Field limits shared by the API validators and the services.</summary>
public static class BudgetRulesLimits
{
    public const int MaxDescription = 500;
    public const int MaxRuleName = 200;
    public const int MaxRuleCode = 100;
}
