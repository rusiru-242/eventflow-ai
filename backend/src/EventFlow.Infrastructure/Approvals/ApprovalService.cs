using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>
/// The manual approval path (DATABASE_DESIGN.md §3.8, §5.4): submission, the reviewers' inbox and decisions.
/// <para>
/// <b>Separation of duties</b> (Q10): nobody decides a request for an event they organize, SystemAdministrator and
/// overrides included (403 <c>self-approval</c>). A normal decision needs <c>approvals.decide_assigned</c> and the
/// request's required role; an override needs <c>approvals.override</c> and a comment, completes an approval on its own
/// and is marked <c>is_override</c> and audited as <c>approval.overridden</c>.
/// </para>
/// <para>
/// <b>Lock order</b> (<see cref="LockOrder"/>): the event row, then venue advisory locks and equipment rows (only when
/// holds change), then the budget row, then the approval request row. Two decisions on one request therefore run one
/// after the other: the second sees the first's result (409 <c>approval-closed</c> or <c>already-decided</c>).
/// </para>
/// </summary>
public sealed class ApprovalService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, EventAccess events, EventStatusChanger statusChanger,
    ReservationLedger reservationLedger, AllocationLedger allocationLedger, AllocationService allocationService, AuditWriter audit,
    IOptions<ApprovalOptions> options, IOptions<VenueOptions> venueOptions, IOptions<ResourceOptions> resourceOptions,
    TimeProvider timeProvider, ILogger<ApprovalService> logger)
{
    /// <summary>Events in these states can be submitted (or resubmitted) for approval.</summary>
    public static readonly IReadOnlySet<EventStatus> SubmittableStatuses = new HashSet<EventStatus>
    {
        EventStatus.Draft, EventStatus.ChangesRequested,
    };

    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    // ---- Submission -----------------------------------------------------------------------------------------

    /// <summary>
    /// Draft/ChangesRequested → UnderReview with a new approval request (events.update_own owner or events.update_any).
    /// Preconditions: dates; an active venue reservation covering them; a budget with at least one line; no Blocking rule
    /// failures (409 <c>not-ready-for-approval</c> lists them). Warnings are returned and recorded in the audit row.
    /// </summary>
    public async Task<SubmissionResponse> SubmitAsync(Guid eventId, CancellationToken ct)
    {
        var owner = await events.ForUpdateAsync(eventId, ct);
        var actor = owner.OrganizerId == UserId ? TransitionActor.Organizer : TransitionActor.Admin;
        var userId = UserId;

        var (request, warnings, extended) = await db.InTransactionAsync(async c =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            // 1. The event row.
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await LoadEventAsync(eventId, c);
            if (!SubmittableStatuses.Contains(ev.Status))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidTransition,
                    $"Only Draft or ChangesRequested events can be submitted for approval; this one is {ev.Status}.",
                    new Dictionary<string, object?> { ["from"] = ev.Status.ToString(), ["to"] = nameof(EventStatus.UnderReview) });
            }

            // 2–3. Venues and equipment of the active holds, then re-read them under the locks; 4. the budget row.
            await LockResourcesAsync(eventId, now, c);
            await BudgetService.LockBudgetAsync(db, eventId, c);
            var facts = await LoadFactsAsync(ev, now, trackResources: true, trackBudget: false, c);
            var (reservations, allocations) = (facts.Reservations, facts.Allocations);
            var (budget, lines, evaluation) = (facts.Budget, facts.Lines, facts.Evaluation);

            var check = EventPreconditions.ForSubmit(facts);
            if (!check.Ok)
            {
                throw ProblemException.Conflict(ProblemTypes.NotReadyForApproval, "The event is not ready for approval.",
                    new Dictionary<string, object?> { ["problems"] = check.Problems, ["ruleFailures"] = check.RuleFailures });
            }

            // Routing: the first active ManualEvent policy whose condition matches.
            var policy = await MatchingPolicyAsync(ev, budget!, lines, c);
            if (policy is null)
            {
                logger.LogWarning("No active {AppliesTo} approval policy matches event {EventId}", ApprovalAppliesTo.ManualEvent, eventId);
                throw ProblemException.Conflict(ProblemTypes.NoApprovalPolicy,
                    "No active approval policy matches this event. An administrator must add or activate one.");
            }

            // 5. Keep the holds alive while the request is reviewed.
            var holds = ExtendHolds(reservations, allocations, now, userId);

            var created = new ApprovalRequest
            {
                EventId = eventId, PolicyId = policy.Id, RequiredRoleId = policy.RequiredRoleId, MinApprovals = policy.MinApprovals,
                Status = ApprovalRequestStatus.Pending, RequestedBy = userId, RequestedAt = now,
            };
            db.ApprovalRequests.Add(created);
            await db.SaveChangesAsync(c);

            await statusChanger.ChangeAsync(eventId, EventStatus.UnderReview, actor, "Submitted for approval", null, c);

            var warningResults = facts.Warnings;
            audit.Add(ApprovalAuditActions.Requested, ApprovalAuditActions.RequestEntity, created.Id.ToString(), userId, new
            {
                eventId, policyId = policy.Id, policyName = policy.Name, created.RequiredRoleId, created.MinApprovals,
                budgetPlanned = evaluation!.Total, warnings = warningResults.Select(w => w.RuleCode).ToArray(),
                holdsExtended = holds.Count,
            });
            Outbox.Add(db, OutboxTypes.ApprovalRequested, new
            {
                approvalRequestId = created.Id, eventId, policyId = policy.Id, created.RequiredRoleId, created.MinApprovals,
                requestedBy = userId, warnings = warningResults.Select(w => w.RuleCode).ToArray(),
            }, now);
            await db.SaveChangesAsync(c);
            return (created, warningResults, holds);
        }, ct);

        var summary = (await SummariesAsync([request], ct))[0];
        return new SubmissionResponse(summary, warnings, extended);
    }

    // ---- Inbox and detail -----------------------------------------------------------------------------------

    /// <summary>
    /// Requests for a role the caller holds, never for events the caller organizes, oldest first.
    /// With <c>mine=false</c>, callers with approvals.override see every request (still not their own events).
    /// </summary>
    public async Task<PagedResponse<ApprovalSummary>> ListAsync(ApprovalListQuery filter, PageRequest page, CancellationToken ct)
    {
        var me = UserId;
        var roleIds = await MyRoleIdsAsync(ct);
        var query =
            from r in db.ApprovalRequests.AsNoTracking()
            join e in db.Events.IgnoreQueryFilters() on r.EventId equals e.Id
            where e.OrganizerId != me
            select r;
        if (filter.Mine || !currentUser.HasPermission(Permissions.Approvals.Override))
        {
            query = query.Where(r => roleIds.Contains(r.RequiredRoleId));
        }

        if (filter.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(r => r.RequestedAt).ThenBy(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return PagedResponse<ApprovalSummary>.Create(await SummariesAsync(rows, ct), page, total);
    }

    /// <summary>One request with everything a reviewer needs (the required role, or approvals.override; else 404).</summary>
    /// <summary>
    /// The organizer's view (Phase 09): every approval request of the event, newest first, with its decisions. The event's
    /// organizer (<c>events.read_own</c>) or <c>events.read_any</c>; anyone else gets 404.
    /// </summary>
    public async Task<IReadOnlyList<EventApprovalResponse>> ForEventAsync(Guid eventId, CancellationToken ct)
    {
        await events.LoadAsync(eventId, Permissions.Events.ReadOwn, Permissions.Events.ReadAny, track: false, ct);
        var requests = await db.ApprovalRequests.AsNoTracking().Where(r => r.EventId == eventId)
            .OrderByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id).ToListAsync(ct);
        if (requests.Count == 0)
        {
            return [];
        }

        var summaries = await SummariesAsync(requests, ct);
        var ids = requests.Select(r => r.Id).ToList();
        var decisions = (await DecisionsQuery(db.ApprovalDecisions.AsNoTracking().Where(d => ids.Contains(d.RequestId))).ToListAsync(ct))
            .ToLookup(d => d.RequestId);
        return [.. summaries.Select(s => new EventApprovalResponse(s, [.. decisions[s.Id].Select(d => d.Decision)]))];
    }

    private sealed record DecisionRow(Guid RequestId, ApprovalDecisionResponse Decision);

    private IQueryable<DecisionRow> DecisionsQuery(IQueryable<ApprovalDecision> source) =>
        from d in source
        join role in db.Roles on d.RoleId equals role.Id
        join p in db.UserProfiles on d.ApproverId equals p.UserId into profiles
        from p in profiles.DefaultIfEmpty()
        orderby d.DecidedAt, d.Id
        select new DecisionRow(d.RequestId, new ApprovalDecisionResponse(d.Id, d.ApproverId, p == null ? null : p.FirstName + " " + p.LastName,
            d.RoleId, role.Name ?? "", d.Decision, d.Comment, d.IsOverride, d.DecidedAt));

    public async Task<ApprovalDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var request = await VisibleRequestAsync(id, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var summary = (await SummariesAsync([request], ct))[0];

        var decisions = await (
                from d in db.ApprovalDecisions.AsNoTracking()
                where d.RequestId == id
                join role in db.Roles on d.RoleId equals role.Id
                join p in db.UserProfiles on d.ApproverId equals p.UserId into profiles
                from p in profiles.DefaultIfEmpty()
                orderby d.DecidedAt, d.Id
                select new ApprovalDecisionResponse(d.Id, d.ApproverId, p == null ? null : p.FirstName + " " + p.LastName, d.RoleId,
                    role.Name ?? "", d.Decision, d.Comment, d.IsOverride, d.DecidedAt))
            .ToListAsync(ct);

        var ev = await db.Events.IgnoreQueryFilters().AsNoTracking().FirstAsync(e => e.Id == request.EventId, ct);
        var category = await db.EventCategories.AsNoTracking().Where(c => c.Id == ev.CategoryId)
            .Select(c => new { c.Name, c.Slug }).FirstAsync(ct);
        var eventSummary = new ApprovalEventSummary(ev.Id, ev.Title, ev.Status, ev.OrganizerId, summary.OrganizerName, category.Name, category.Slug,
            ev.StartsAt, ev.EndsAt, ev.TimeZone, ev.ExpectedAttendance);

        ApprovalBudgetSummary? budgetSummary = null;
        var budget = await db.EventBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.EventId == ev.Id, ct);
        if (budget is not null)
        {
            var items = await db.BudgetItems.AsNoTracking().Where(i => i.BudgetId == budget.Id && i.RemovedAt == null)
                .OrderBy(i => i.Category).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id).ToListAsync(ct);
            var lines = items.Select(i => new BudgetLine(i.Id, i.Category, i.Description, i.Amount)).ToList();
            var evaluation = await BudgetService.EvaluateAsync(db, budget, lines, now, ct);
            budgetSummary = new ApprovalBudgetSummary(budget.Id, budget.Currency, Money.Format(budget.TotalLimit), evaluation.Total, budget.Status,
                items.Select(BudgetService.ToResponse).ToList(), evaluation);
        }

        var reservation = await (
                from r in db.VenueReservations.AsNoTracking()
                where r.EventId == ev.Id
                join v in db.Venues.IgnoreQueryFilters() on r.VenueId equals v.Id
                orderby r.Status == BookingStatus.Confirmed || r.Status == BookingStatus.Held descending, r.CreatedAt descending, r.Id
                select new { r, v.Name })
            .FirstOrDefaultAsync(ct);
        var allocations = await db.ResourceAllocations.AsNoTracking()
            .Where(a => a.EventId == ev.Id && (a.Status == BookingStatus.Held || a.Status == BookingStatus.Confirmed))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);

        return new ApprovalDetail(summary, decisions, eventSummary, budgetSummary,
            reservation is null ? null : ReservationService.ToResponse(reservation.r, reservation.Name),
            await allocationService.ToResponsesAsync(allocations, ct));
    }

    // ---- Decisions ------------------------------------------------------------------------------------------

    /// <summary>
    /// Records a decision. Reject → request and event Rejected, the venue reservation and allocations released;
    /// RequestChanges → both ChangesRequested (holds stay); Approve → once the Approve decisions reach min_approvals
    /// (an override completes it at once), both Approved.
    /// </summary>
    public async Task<DecisionResult> DecideAsync(Guid id, DecisionCommand command, CancellationToken ct)
    {
        var me = UserId;
        var request = await db.ApprovalRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct)
                      ?? throw ProblemException.NotFound("The approval request does not exist.");
        var roleIds = await MyRoleIdsAsync(ct);
        var holdsRole = roleIds.Contains(request.RequiredRoleId);
        var mayOverride = currentUser.HasPermission(Permissions.Approvals.Override);
        if (!holdsRole && !mayOverride)
        {
            throw ProblemException.NotFound("The approval request does not exist.");
        }

        // Separation of duties comes first: it binds every caller and every kind of decision.
        var organizerId = await db.Events.IgnoreQueryFilters().Where(e => e.Id == request.EventId).Select(e => e.OrganizerId).FirstAsync(ct);
        if (organizerId == me)
        {
            throw SelfApproval();
        }

        var comment = string.IsNullOrWhiteSpace(command.Comment) ? null : command.Comment.Trim();
        if (command.Override)
        {
            if (!mayOverride)
            {
                throw ProblemException.Forbidden("Overriding an approval needs the approvals.override permission.");
            }

            if (comment is null)
            {
                throw ProblemException.Validation("comment", "An override needs a comment explaining it.");
            }
        }
        else if (!holdsRole)
        {
            throw ProblemException.Forbidden("This request is assigned to a role you do not hold. Decide it with override: true.");
        }

        if (command.Decision != ApprovalDecisionType.Approve && comment is null)
        {
            throw ProblemException.Validation("comment", "Rejecting or requesting changes needs a comment.");
        }

        var roleId = holdsRole ? request.RequiredRoleId : await OverrideRoleIdAsync(me, ct);
        var eventId = request.EventId;

        try
        {
            var (closed, decision) = await db.InTransactionAsync(async c =>
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;

                // 1. The event row; 2–3. resources only when a rejection releases them; 5. the request row.
                await LockOrder.LockEventAsync(db, eventId, c);
                if (command.Decision == ApprovalDecisionType.Reject)
                {
                    await LockResourcesAsync(eventId, now, c);
                }

                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM approval_requests WHERE id = {id} FOR UPDATE", c);
                var current = await db.ApprovalRequests.FirstAsync(r => r.Id == id, c);
                if (current.Status != ApprovalRequestStatus.Pending)
                {
                    throw ProblemException.Conflict(ProblemTypes.ApprovalClosed, $"The approval request is already {current.Status}.",
                        new Dictionary<string, object?> { ["status"] = current.Status.ToString() });
                }

                var ev = await LoadEventAsync(eventId, c);
                if (ev.OrganizerId == me)
                {
                    throw SelfApproval();
                }

                if (await db.ApprovalDecisions.AnyAsync(d => d.RequestId == id && d.ApproverId == me, c))
                {
                    throw AlreadyDecided();
                }

                var made = new ApprovalDecision
                {
                    RequestId = id, ApproverId = me, RoleId = roleId, Decision = command.Decision, Comment = comment,
                    IsOverride = command.Override, DecidedAt = now,
                };
                db.ApprovalDecisions.Add(made);

                var approvals = await db.ApprovalDecisions.CountAsync(d => d.RequestId == id && d.Decision == ApprovalDecisionType.Approve, c)
                                + (command.Decision == ApprovalDecisionType.Approve ? 1 : 0);
                EventStatus? eventTo = command.Decision switch
                {
                    ApprovalDecisionType.Reject => EventStatus.Rejected,
                    ApprovalDecisionType.RequestChanges => EventStatus.ChangesRequested,
                    _ when command.Override || approvals >= current.MinApprovals => EventStatus.Approved,
                    _ => null,
                };
                if (eventTo is { } target)
                {
                    current.Status = target switch
                    {
                        EventStatus.Rejected => ApprovalRequestStatus.Rejected,
                        EventStatus.ChangesRequested => ApprovalRequestStatus.ChangesRequested,
                        _ => ApprovalRequestStatus.Approved,
                    };
                    current.ClosedAt = now;
                }

                await db.SaveChangesAsync(c);

                if (eventTo is { } to)
                {
                    await statusChanger.ChangeAsync(eventId, to, TransitionActor.System, $"Approval request {command.Decision}", null, c);
                }

                if (command.Decision == ApprovalDecisionType.Reject)
                {
                    await reservationLedger.EndForEventAsync(eventId, BookingStatus.Released, "approval_rejected", now, me, c);
                    await allocationLedger.EndForEventAsync(eventId, "approval_rejected", now, me, c);
                }

                audit.Add(command.Override ? ApprovalAuditActions.Overridden : ApprovalAuditActions.Decided, ApprovalAuditActions.RequestEntity,
                    id.ToString(), me, new
                    {
                        eventId, decision = command.Decision.ToString(), isOverride = command.Override, comment, roleId,
                        requestStatus = current.Status.ToString(), approvals, current.MinApprovals,
                    });
                Outbox.Add(db, OutboxTypes.ApprovalDecided, new
                {
                    approvalRequestId = id, eventId, decision = command.Decision.ToString(), isOverride = command.Override, decidedBy = me,
                    requestStatus = current.Status.ToString(), eventStatus = (eventTo ?? EventStatus.UnderReview).ToString(),
                }, now);
                await db.SaveChangesAsync(c);
                return (current, made);
            }, ct);

            var names = await db.UserProfiles.AsNoTracking().Where(p => p.UserId == me).Select(p => p.FirstName + " " + p.LastName).FirstOrDefaultAsync(ct);
            var roleName = await db.Roles.AsNoTracking().Where(r => r.Id == roleId).Select(r => r.Name).FirstAsync(ct);
            return new DecisionResult((await SummariesAsync([closed], ct))[0],
                new ApprovalDecisionResponse(decision.Id, me, names, roleId, roleName ?? "", decision.Decision, decision.Comment, decision.IsOverride,
                    decision.DecidedAt));
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_approval_decisions_request_id_approver_id"))
        {
            throw AlreadyDecided();
        }
    }

    // ---- Shared helpers -------------------------------------------------------------------------------------

    /// <summary>
    /// Locks (LockOrder steps 2–3) the venues of the event's active reservations and the equipment rows of its active
    /// allocations. New holds for the event need the event row, which the caller holds, so the set can only shrink.
    /// </summary>
    internal async Task LockResourcesAsync(Guid eventId, DateTime now, CancellationToken ct)
    {
        var (reservations, allocations) = await ActiveResourcesAsync(eventId, now, track: false, ct);
        await LockOrder.LockVenuesAsync(db, reservations.Select(r => r.VenueId), ct);
        await LockOrder.LockEquipmentAsync(db, allocations.Select(a => a.EquipmentId), ct, includeDeleted: true);
    }

    /// <summary>
    /// Everything <see cref="EventPreconditions"/> decides on: the active holds, the budget with its active lines and rule
    /// evaluation, and the ticket types. Commands call it after taking their locks; the readiness checklist without.
    /// </summary>
    internal async Task<EventFacts> LoadFactsAsync(Event ev, DateTime now, bool trackResources, bool trackBudget, CancellationToken ct)
    {
        var (reservations, allocations) = await ActiveResourcesAsync(ev.Id, now, trackResources, ct);
        var budgets = trackBudget ? db.EventBudgets : db.EventBudgets.AsNoTracking();
        var budget = await budgets.FirstOrDefaultAsync(b => b.EventId == ev.Id, ct);
        var lines = budget is null ? [] : await BudgetService.ActiveLinesAsync(db, budget.Id, ct);
        var evaluation = budget is null ? null : await BudgetService.EvaluateAsync(db, budget, lines, now, ct);
        var ticketTypes = await db.TicketTypes.AsNoTracking().Where(t => t.EventId == ev.Id).ToListAsync(ct);
        return new EventFacts(ev, reservations, allocations, budget, lines, evaluation, ticketTypes, now);
    }

    /// <summary>The first active ManualEvent approval policy whose condition matches the event (null: none, submit fails).</summary>
    internal async Task<ApprovalPolicy?> MatchingPolicyAsync(Event ev, EventBudget budget, IReadOnlyList<BudgetLine> lines, CancellationToken ct)
    {
        var policies = await db.ApprovalPolicies.AsNoTracking()
            .Where(p => p.IsActive && p.AppliesTo == ApprovalAppliesTo.ManualEvent).ToListAsync(ct);
        return ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.ManualEvent, await FactsAsync(ev, budget, lines, ct));
    }

    /// <summary>Confirmed and unexpired Held reservations and allocations of the event.</summary>
    internal async Task<(List<VenueReservation> Reservations, List<ResourceAllocation> Allocations)> ActiveResourcesAsync(
        Guid eventId, DateTime now, bool track, CancellationToken ct)
    {
        var reservations = track ? db.VenueReservations : db.VenueReservations.AsNoTracking();
        var allocations = track ? db.ResourceAllocations : db.ResourceAllocations.AsNoTracking();
        return (
            await reservations.Where(r => r.EventId == eventId &&
                                          (r.Status == BookingStatus.Confirmed || (r.Status == BookingStatus.Held && r.HoldExpiresAt > now)))
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(ct),
            await allocations.Where(a => a.EventId == eventId &&
                                         (a.Status == BookingStatus.Confirmed || (a.Status == BookingStatus.Held && a.HoldExpiresAt > now)))
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct));
    }

    /// <summary>Moves Held expiries to now + ReviewHoldDuration, capped by each hold's maximum; never earlier than they are.</summary>
    private List<HoldExtension> ExtendHolds(
        IEnumerable<VenueReservation> reservations, IEnumerable<ResourceAllocation> allocations, DateTime now, Guid actorId)
    {
        var wanted = now + options.Value.ReviewHoldDuration;
        var extended = new List<HoldExtension>();
        foreach (var r in reservations.Where(r => r.Status == BookingStatus.Held))
        {
            var target = Min(wanted, r.CreatedAt + venueOptions.Value.MaxHoldDuration);
            if (r.HoldExpiresAt is { } expires && target > expires)
            {
                r.HoldExpiresAt = target;
                audit.Add(VenueAuditActions.HoldExtended, VenueAuditActions.ReservationEntity, r.Id.ToString(), actorId,
                    new { previousHoldExpiresAt = expires, holdExpiresAt = target, reason = "approval_review" });
                extended.Add(new HoldExtension("reservation", r.Id, expires, target));
            }
        }

        foreach (var a in allocations.Where(a => a.Status == BookingStatus.Held))
        {
            var target = Min(wanted, a.CreatedAt + resourceOptions.Value.MaxHoldDuration);
            if (a.HoldExpiresAt is { } expires && target > expires)
            {
                a.HoldExpiresAt = target;
                audit.Add(ResourceAuditActions.HoldExtended, ResourceAuditActions.AllocationEntity, a.Id.ToString(), actorId,
                    new { previousHoldExpiresAt = expires, holdExpiresAt = target, reason = "approval_review" });
                extended.Add(new HoldExtension("allocation", a.Id, expires, target));
            }
        }

        return extended;
    }

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;

    private async Task<PolicyFacts> FactsAsync(Event ev, EventBudget budget, IReadOnlyList<BudgetLine> lines, CancellationToken ct)
    {
        var slug = await db.EventCategories.AsNoTracking().Where(c => c.Id == ev.CategoryId).Select(c => c.Slug).FirstOrDefaultAsync(ct);
        var snapshot = new BudgetSnapshot(budget.TotalLimit, lines);
        decimal? hours = ev.StartsAt is { } s && ev.EndsAt is { } e ? MoneyMath.Round((decimal)(e - s).TotalHours) : null;
        return new PolicyFacts(snapshot.Total, budget.TotalLimit, snapshot.CategoryTotals(), ev.ExpectedAttendance, slug, hours);
    }

    private async Task<ApprovalRequest> VisibleRequestAsync(Guid id, CancellationToken ct)
    {
        var request = await db.ApprovalRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null || !(currentUser.HasPermission(Permissions.Approvals.Override) || (await MyRoleIdsAsync(ct)).Contains(request.RequiredRoleId)))
        {
            throw ProblemException.NotFound("The approval request does not exist.");
        }

        return request;
    }

    /// <summary>The caller's roles, from the database (not the token), so a role removed a moment ago no longer counts.</summary>
    private async Task<List<Guid>> MyRoleIdsAsync(CancellationToken ct)
    {
        var me = UserId;
        return await db.UserRoles.AsNoTracking().Where(ur => ur.UserId == me).Select(ur => ur.RoleId).ToListAsync(ct);
    }

    /// <summary>A role of the caller that grants approvals.override (the role recorded on an override decision).</summary>
    private async Task<Guid> OverrideRoleIdAsync(Guid userId, CancellationToken ct) =>
        await (
            from ur in db.UserRoles.AsNoTracking()
            where ur.UserId == userId
            join rp in db.RolePermissions on ur.RoleId equals rp.RoleId
            join p in db.Permissions on rp.PermissionId equals p.Id
            where p.Code == Permissions.Approvals.Override
            orderby ur.RoleId
            select (Guid?)ur.RoleId).FirstOrDefaultAsync(ct)
        ?? throw ProblemException.Forbidden("None of your roles grants approvals.override.");

    internal async Task<List<ApprovalSummary>> SummariesAsync(IReadOnlyList<ApprovalRequest> requests, CancellationToken ct)
    {
        var eventIds = requests.Select(r => r.EventId).Distinct().ToList();
        var requestIds = requests.Select(r => r.Id).ToList();
        var policyIds = requests.Where(r => r.PolicyId != null).Select(r => r.PolicyId!.Value).Distinct().ToList();
        var roleIds = requests.Select(r => r.RequiredRoleId).Distinct().ToList();

        var eventsById = await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => eventIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);
        var organizerIds = eventsById.Values.Select(e => e.OrganizerId).Distinct().ToList();
        var names = await db.UserProfiles.AsNoTracking().Where(p => organizerIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.FirstName + " " + p.LastName, ct);
        var policies = await db.ApprovalPolicies.AsNoTracking().Where(p => policyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name ?? "", ct);
        var approvals = await db.ApprovalDecisions.AsNoTracking()
            .Where(d => requestIds.Contains(d.RequestId) && d.Decision == ApprovalDecisionType.Approve)
            .GroupBy(d => d.RequestId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var budgets = await db.EventBudgets.AsNoTracking().Where(b => eventIds.Contains(b.EventId))
            .Select(b => new
            {
                b.EventId, b.Currency,
                Planned = db.BudgetItems.Where(i => i.BudgetId == b.Id && i.RemovedAt == null).Sum(i => (decimal?)i.Amount) ?? 0m,
            })
            .ToDictionaryAsync(b => b.EventId, ct);

        return requests.Select(r =>
        {
            var e = eventsById[r.EventId];
            var b = budgets.GetValueOrDefault(r.EventId);
            return new ApprovalSummary(r.Id, r.EventId, e.Title, e.Status, e.OrganizerId, names.GetValueOrDefault(e.OrganizerId), e.StartsAt, e.EndsAt,
                r.Status, r.PolicyId, r.PolicyId is { } pid ? policies.GetValueOrDefault(pid) : null, r.RequiredRoleId,
                roles.GetValueOrDefault(r.RequiredRoleId, ""), r.MinApprovals, approvals.GetValueOrDefault(r.Id), r.RequestedBy, r.RequestedAt,
                r.ClosedAt, b is null ? null : Money.Format(b.Planned), b?.Currency);
        }).ToList();
    }

    private async Task<Event> LoadEventAsync(Guid eventId, CancellationToken ct) =>
        await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct)
        ?? throw ProblemException.NotFound("The event does not exist.");

    private static ProblemException SelfApproval() =>
        new(403, ProblemTypes.SelfApproval, "You cannot decide an approval request for an event you organize.");

    private static ProblemException AlreadyDecided() =>
        ProblemException.Conflict(ProblemTypes.AlreadyDecided, "You have already decided this approval request.");
}
