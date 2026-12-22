# EventFlow AI — System Architecture

Components, boundaries, data flow and deployment topology. The foundational structure is recorded in [ADR 0001](adr/0001-monorepo-and-layered-backend.md).

> Updated every phase as the architecture evolves (see [PROJECT_PROGRESS.md](PROJECT_PROGRESS.md)).

## Backend architecture (API)

The API is a modular monolith in four projects (ADR 0001). Where each kind of code lives is recorded in
[ADR 0003](adr/0003-application-services-in-infrastructure.md):

| Project | Holds | Example |
|---|---|---|
| `EventFlow.Domain` | Entities and pure rules, unit-tested without a database | `EventStateMachine`, `EventEditRules`, `SlugGenerator`, `VenuePricing` |
| `EventFlow.Application` | Shared contracts without persistence details | `Permissions`, `ProblemException`, `PageRequest`, `ICurrentUserAccessor` |
| `EventFlow.Infrastructure` | Feature services, access helpers, status changers, background jobs, EF Core | `EventService`, `EventAccess`, `EventStatusChanger`, `VenueAccess`, `ReservationService` |
| `EventFlow.Api` | Thin endpoints (bind, validate, call one service, map to HTTP), filters, auth policies | `EventEndpoints`, `IdempotencyFilter`, `EntityTags` |

Feature services use `EventFlowDbContext` directly because their guarantees (conditional updates, row and advisory
locks, exclusion constraints) are database behaviour; they are tested against PostgreSQL with Testcontainers.

## Frontend architecture (web)

The web app (`frontend/`) is a single-page React app that talks only to the EventFlow API. It never sees a
database, a secret or another service. Design tokens, components and accessibility rules are in
[UI_DESIGN_SYSTEM.md](UI_DESIGN_SYSTEM.md).

### Layers

| Folder | Holds |
|---|---|
| `src/app/` | App shell: `router.tsx` (route table), `navigation.ts` (portals and nav items), `guards.tsx`, `route-modules.ts` (lazy chunks), `phases.ts`, `query-client.ts` |
| `src/layouts/` | `RootLayout` (toasts, tooltips, suspense), `PublicLayout` (marketing header and footer), `PortalLayout` (sidebar, top bar, breadcrumbs) |
| `src/pages/` | Pages shared by every portal: 403, 404, route error, placeholders |
| `src/features/<area>/` | One folder per business area: pages, API calls (TanStack Query), schemas (Zod) |
| `src/components/` | Shared composites (PageHeader, DataTable, StatusBadge, states, forms); `components/ui/` holds the shadcn/ui primitives |
| `src/lib/` | API client, permission helpers, status mapping, theme store, error text; `lib/api/` holds the generated API types (`schema.d.ts`), their aliases (`types.ts`) and every query key (`query-keys.ts`) |
| `src/stores/` | Zustand stores for client state (the in-memory session) |
| `src/dev/` | `/dev/ui` component catalogue: development builds only |

Server state lives in TanStack Query (`['me']` holds the signed-in user, with roles and permissions; the event,
registration, ticket and check-in hooks in `features/{events,registrations,tickets}/api.ts` use the keys and
invalidation rules of `lib/api/query-keys.ts`). API types are generated from the backend's committed OpenAPI
document (`npm run gen:api`), so a backend contract change that the web app has not picked up fails CI. Client state
lives in Zustand (the access token, in memory only; the theme). Forms use React Hook Form with Zod schemas.

### Routes and portals

| Area | Path | Who | Built in |
|---|---|---|---|
| Public site | `/`, `/events`, `/events/:slug`, `/features`, `/about`, `/contact` | Everyone | Phase 09 |
| Authentication | `/login`, `/register`, `/register/check-email`, `/confirm-email`, `/forgot-password`, `/reset-password` | Everyone | Phase 03 |
| Attendee portal | `/app/...` | Any signed-in user | Phase 09 (dashboard, discover, registrations, tickets, notifications, profile) |
| Organizer portal | `/organizer/...` | `events.create` or `events.read_own` | Phase 10 (AI pages 13–17) |
| Admin portal | `/admin/...` | Any staff permission; each page needs its own | Phase 11 |
| Account | `/me` | Any signed-in user | Phase 03 |

The three portals, their pages and the permission each page needs are data in `src/app/navigation.ts`. The same
data builds the routes, the sidebar, the portal switcher and the breadcrumbs, so a page cannot appear in the
navigation without its guard. A built page is mapped in `PORTAL_PAGES` (`src/app/route-modules.ts`); pages that
later phases build show a "This page is built in Phase NN" placeholder, never sample data.

Guards (UI convenience only; the API enforces every permission):

1. `ProtectedRoute`: no session → `/login?returnTo=<path>`.
2. `RequirePermissions` per portal and per page: missing permission → the 403 page at the same URL.
3. Unknown URL → 404 page. A render error → the route error page.

After sign-in the user goes to `returnTo` if given, otherwise to `/portal`, which redirects to the home portal:
staff → `/admin`, organizer → `/organizer`, everyone else → `/app`.

### Code splitting

Every page and layout is a lazy chunk (`src/app/lazy-page.ts`); vendors are split into `react`, `radix`, `forms`,
`signalr`, `qrcode` and `vendor` chunks (`signalr` loads with the portal layout, `qrcode` with the ticket page; neither
is in `index.html`). After a successful sign-in the portal chunks are prefetched. No chunk may exceed 500 kB
(Vite's warning limit). `/dev/ui` is imported only under `import.meta.env.DEV`, so production builds leave it out.

### Security in the browser

The production build ships a strict Content Security Policy and the host must send the matching headers
([SECURITY.md §10](SECURITY.md#10-content-security-policy-and-security-headers)). The access token stays in memory,
and the refresh token is an HttpOnly cookie the browser script cannot read.

### Live notifications

`LiveNotifications` (mounted by the portal layout) opens one SignalR connection to `/hubs/notifications` for the
signed-in user (`@microsoft/signalr`, WebSockets with Server-Sent Events as the fallback; long polling is off). The
access token is sent by `accessTokenFactory`, which refreshes it first when it expires within 30 seconds. Reconnects
wait 0, 2, 5, 10, 20 and then 30 seconds (with up to 20 % jitter) and never give up; the first start retries the same
way. `notificationCreated` invalidates the notifications, dashboard and `me` queries and shows a toast;
`unreadCountChanged` writes the bell's count into the query cache. Without a connection the bell still works from
the REST endpoints, it just updates on the next refetch.

## Event lifecycle

Every status change goes through `EventStatusChanger` (Infrastructure): it locks the event row, checks the
transition table in `EventStateMachine` (Domain) for the transition and for who may trigger it, runs the guards,
then updates the event and writes `event_status_history` and an audit entry in **one transaction**. Illegal
transitions answer 409 `invalid-transition`. Cancelling also cancels every active registration and ticket, sets
`sold` to 0, deletes the unpromoted waitlist entries and queues one `event.cancelled` outbox message per affected
user, in the same transaction.

Solid arrows are available through the API. `POST /api/v1/events/{id}/transitions` runs the Draft/Scheduled/
Published ones (Phase 05); the approval path (Phase 08) has its own endpoints: `submit-for-approval`, decisions on
`/approvals/{id}/decisions` and `schedule`. `/transitions` answers 409 `transition-not-available` for those, with
`use` naming the endpoint. Dashed statuses are reached only through later phases (the planning agent, a later phase).

```mermaid
stateDiagram-v2
    [*] --> Draft : POST /events
    Draft --> Cancelled : organizer / admin
    Draft --> UnderReview : submit-for-approval (organizer / admin)
    ChangesRequested --> UnderReview : submit-for-approval (organizer / admin)
    UnderReview --> Approved : decisions reach quorum, or override (system)
    UnderReview --> ChangesRequested : RequestChanges decision (system)
    UnderReview --> Rejected : Reject decision (system, releases holds)
    Approved --> Scheduled : schedule (organizer / admin, locks budget)
    Scheduled --> Published : organizer / admin (guard dates, visibility, ticket type)
    Scheduled --> Cancelled : organizer / admin
    Published --> Cancelled : organizer / admin (cascade)
    Published --> Completed : organizer / admin / system (guard ended)

    Draft --> Submitted : later (Phase 14+)
    Submitted --> Planning : later, system
    Planning --> ProposalReady : later, system
    Planning --> PlanningFailed : later, system
    PlanningFailed --> Planning : later
    PlanningFailed --> Draft : later
    ProposalReady --> UnderReview : later
    ChangesRequested --> Submitted : later
    ChangesRequested --> Draft : later

    Completed --> [*]
    Cancelled --> [*]
    Rejected --> [*]

    classDef later stroke-dasharray: 4 4
    class Submitted,Planning,PlanningFailed,ProposalReady later
```

Mermaid state diagrams cannot dash individual arrows, so the statuses that are only reached through later-phase
transitions are drawn dashed, and those arrows are labelled "later". The table, with the actor of each
transition, is the source of truth: `backend/src/EventFlow.Domain/Events/EventStateMachine.cs` (unit-tested).

| From | To | Triggered by | API |
|---|---|---|---|
| Draft | Submitted | organizer, admin | no (planning, a later phase) |
| Draft | Cancelled | organizer, admin | `/transitions` |
| Draft | UnderReview | organizer, admin | `submit-for-approval` (Phase 08) |
| Submitted | Planning | system | no |
| Planning | ProposalReady / PlanningFailed | system | no |
| PlanningFailed | Planning | organizer, system | no |
| PlanningFailed | Draft | organizer, admin | no |
| ProposalReady | UnderReview | organizer, system | no |
| UnderReview | Approved / ChangesRequested / Rejected | system (approval decisions) | `/approvals/{id}/decisions` (Phase 08) |
| ChangesRequested | UnderReview | organizer, admin | `submit-for-approval` (Phase 08) |
| ChangesRequested | Submitted / Draft | organizer, admin | no |
| Approved | Scheduled | organizer, admin, system | `schedule` (Phase 08) |
| Scheduled | Published | organizer, admin | `/transitions` |
| Scheduled | Cancelled | organizer, admin | `/transitions` |
| Published | Completed | organizer, admin, system | `/transitions` |
| Published | Cancelled | organizer, admin | `/transitions` |

Guards: Approved, Scheduled and Published need both dates; Published also needs a visibility and at least one
ticket type whose sales end no later than the event; Completed needs the event to have ended.

### Manual planning path (Phase 08)

```mermaid
sequenceDiagram
    autonumber
    actor O as Organizer
    participant API as API
    participant DB as PostgreSQL
    actor A as Approver
    O->>API: POST /events/{id}/budget, …/budget/items (Draft)
    O->>API: POST /events/{id}/submit-for-approval
    API->>DB: lock event → venues → equipment → budget row
    API->>DB: check dates, reservation, lines, Blocking rules; pick policy
    API->>DB: insert approval_request, event → UnderReview, extend holds, audit, outbox approval.requested
    API-->>O: 200 request + warnings + holdsExtended
    Note over API,DB: ApprovalReminders job: approval.reminder after 24 h
    A->>API: GET /approvals (mine), GET /approvals/{id}
    A->>API: POST /approvals/{id}/decisions {Approve}
    API->>DB: lock event → request row; separation of duties; count quorum
    API->>DB: decision, request Approved, event → Approved, audit, outbox approval.decided
    API-->>A: 200 request + decision
    Note over O,API: venue manager / resource manager confirm the holds
    O->>API: POST /events/{id}/schedule
    API->>DB: one transaction: re-check Confirmed holds and rules, lock budget, event → Scheduled, audit + outbox event.scheduled
    API-->>O: 200 Scheduled, budget Locked
```

A Reject decision instead moves the event to Rejected and releases its reservation and allocations in the same
transaction (it also locks the venues and equipment of the active holds, in the global order). RequestChanges moves
it to ChangesRequested, where the budget can change again before a new submission.

## Registrations, seats and check-in

All writes take locks in the same order, so they cannot deadlock each other: the **event row** first (`FOR
SHARE` for registering, cancelling a registration and joining the waitlist; `FOR UPDATE` for a status change), then
the **ticket-type row**.

- **Registering** claims a seat with one conditional `UPDATE ticket_types SET sold = sold + 1 WHERE sold < capacity
  AND <sales window open>` (DATABASE_DESIGN.md §5.3). One row: insert the registration and a ticket with a random
  128-bit code. Zero rows: `sold-out` or `sales-closed`. `ck_ticket_types_sold_le_capacity` and
  `ux_event_registrations_active` are the backstops; 50 parallel requests for 10 seats are tested to sell exactly 10.
- **Cancelling** a registration cancels it and its ticket, decrements `sold` and, in the same transaction, promotes
  the first waiting user (seat claim, registration, ticket, `promoted_at`, outbox `registration.promoted`).
- **Waitlist positions** are `max(position) + 1` under the ticket-type row lock (`ux_waitlist_ticket_type_id_position`
  is the backstop).
- **Check-in** verifies the signed QR payload, then flips the ticket from Valid to Used with one conditional
  `UPDATE` and inserts the `check_ins` row in the same transaction: parallel scans of one ticket admit exactly one.
- **Idempotency keys** are reserved with `INSERT … ON CONFLICT DO NOTHING` outside the business transaction, so a
  retry that arrives while the first request runs sees it in flight.

Outbox messages (`event.cancelled`, `registration.cancelled`, `registration.promoted`) are written in the same
transaction as the change; the dispatcher that sends the notifications comes in a later phase.

## Venues and reservations

A reservation holds a venue for one event over a half-open window `[from, to)`. The database is the final judge of
overlaps: the exclusion constraint on active reservations and the triggers that compare reservations with blocks
(DATABASE_DESIGN.md §4.2) reject a clash even if two API instances race. The service checks first so it can
answer with a useful problem, and translates a constraint error into `venue-conflict`, `venue-blocked` or
`venue-block-conflict` with the conflicting window.

```mermaid
stateDiagram-v2
    [*] --> Held: POST /events/{id}/reservations
    Held --> Confirmed: confirm (venue manager, before holdExpiresAt)
    Held --> Held: extend-hold (up to MaxHoldDuration)
    Held --> Released: release (organizer or venue manager)
    Held --> Released: hold expired (job, or the next booking of the venue)
    Confirmed --> Released: release
    Held --> Cancelled: event cancelled
    Confirmed --> Cancelled: event cancelled
    Held --> Released: event deleted
    Confirmed --> Released: event deleted
    Released --> [*]
    Cancelled --> [*]
```

- **Busy** means a block, a Confirmed reservation, or a Held reservation whose `hold_expires_at` is in the future.
  An expired hold stops blocking the venue at once, before any job has run.
- **Lock order**: the event row (`FOR UPDATE`), then the venue advisory locks
  (`pg_advisory_xact_lock(hashtextextended('eventflow:venue:' || id, 0))`, the key the triggers also take) in
  ascending venue-id order, then reservation rows. Booking, confirming, releasing, blocking, the expiry job and the
  event status changer all follow it, so they cannot deadlock each other. These transactions run at READ COMMITTED
  so a statement sees rows committed by the transaction that held the lock before it. Equipment extends the order:
  see [Global lock order](#global-lock-order).
- A booking first releases the expired holds of the target venue and of the event's other venues, in the same
  transaction, so a slot whose hold has just expired can be taken without waiting for the job.
- `ReservationLedger` is the one place that ends reservations in bulk (expiry, event cancel/delete). Every change
  writes an audit row and an outbox message (`reservation.held`, `.confirmed`, `.released`, `.expired`,
  `.cancelled`) in the same transaction.
- Pricing (`VenuePricing`) is a pure domain function: hours are rounded up; days are the calendar days touched in
  the venue's time zone; the daily price wins only if strictly cheaper. The price is stored on the reservation when
  it is held.

## Equipment and allocations

An allocation holds a quantity of one equipment item for one event over a half-open window `[from, to)`. Unlike
venues, an item can serve several events at once up to its capacity, so no database constraint can judge a clash:
the API enforces stock under a row lock.

### Global lock order

Every transaction that touches events, venues or equipment takes its locks in this order, skipping the levels it
does not need. `LockOrder` (`EventFlow.Infrastructure/Common/LockOrder.cs`) is the only code that takes them.

| # | Lock | Taken by |
|---|---|---|
| 1 | Event row, `SELECT … FROM events … FOR UPDATE` | event status changes and delete, reservation and allocation requests |
| 2 | Venue advisory locks, ascending venue id | reservations, blocks, the venue expiry job, the event status changer |
| 3 | Equipment rows, `SELECT id FROM equipment WHERE id = ANY(…) ORDER BY id FOR UPDATE`, one statement | allocations (create, confirm, release, extend, expiry, event cascade), movements, stock adjustments, unit changes, item delete |
| 4 | Budget row (`event_budgets … FOR UPDATE`) | budget changes, submit for approval, schedule |
| 5 | Reservation, allocation and approval request rows (`FOR UPDATE`, ascending id) | the ledgers, movements, approval decisions |

"Ascending" is PostgreSQL's uuid order, which `LockOrder.Ascending` reproduces in C# (big-endian bytes). Locking
all equipment rows of a request in one ordered statement means two requests for the same items in opposite orders
queue behind each other instead of deadlocking. Because no transaction ever waits for a lower level while holding a
higher one, no wait-for cycle can form. The integration tests check this under load: the API's execution strategy
would silently retry a deadlock, so they count SQLSTATE 40P01 failures with a command interceptor and compare
`pg_stat_database.deadlocks` before and after, and a deliberate deadlock proves the detectors work.

An allocation request therefore locks the event, then the venues of the event's active reservation (so the
reservation cannot be released or moved while the window is checked against it), then its equipment rows.
Cancelling an event locks the event, its venues, then the equipment of its allocations, and ends both kinds of
booking in the same transaction.

### Allocation lifecycle

```mermaid
stateDiagram-v2
    [*] --> Held: POST /events/{id}/allocations (all items or none)
    Held --> Confirmed: confirm (resource manager, before holdExpiresAt)
    Held --> Held: extend-hold (up to Resources:MaxHoldDuration)
    Held --> Released: release (organizer or resource manager)
    Held --> Released: hold expired (job, or the next request for the item)
    Confirmed --> Released: release (nothing outstanding)
    Held --> Released: event cancelled or deleted
    Confirmed --> Released: event cancelled or deleted
    Released --> [*]
```

- **Demand** is Confirmed allocations plus Held allocations whose `hold_expires_at` is in the future. An expired hold
  stops counting at once; `AllocationLedger` marks it Released later (job, or the next request for the item).
- **Capacity** is `total_quantity` for a counted item, and the Available + InUse units for a serialized one.
- A request fits when, for every item, `requested + peak ≤ capacity`, with the peak read after the item's row lock.
  The lock is held until commit, so two requests for the last units cannot both pass.
- `AllocationLedger` is the one place that ends allocations in bulk (expiry, event cancel/delete), with an audit row
  and an outbox message (`allocation.expired`, `allocation.released`) per allocation, in the same transaction.
- **Movements** (check-out, return, damaged, lost) are an append-only ledger per allocation. The outstanding count
  (`checked out − returned − damaged − lost`) stays between 0 and the allocated quantity. A serialized unit's status
  follows its movements (InUse, Available, Maintenance, Retired); a loss reduces stock.

### Exact peak demand

The question "how many units are in use at once during `[from, to)`" is answered exactly, not with the
conservative sum of every allocation that touches the window. `EquipmentStock.PeakAsync` runs a sweep in SQL:

1. Take the active allocations of the items that overlap the window and clip each one to it
   (`greatest(lower(during), from)`, `least(upper(during), to)`).
2. Turn each into two events: `+quantity` at its start, `−quantity` at its end.
3. Add up the events at each instant (`GROUP BY equipment_id, t`), so an allocation ending at 11:00 and another
   starting at 11:00 net out instead of counting twice (the windows are half-open).
4. Take the running sum in time order (`sum(delta) OVER (PARTITION BY equipment_id ORDER BY t)`); the peak is its
   maximum, or 0.

This is O(n log n) in the overlapping allocations and runs in one statement for all items of a request. The same
algorithm in C# (`PeakDemand.Profile`/`Peak`/`Shortages`, domain layer) builds the demand segments for the
availability response and the shortage report. A shared set of cases (`tests/Shared/PeakDemandCases.cs`) runs
against both, including cases where the exact peak is well below the conservative sum: for 6 units from 09:00 to
11:00 and 6 from 11:00 to 13:00, the peak in 10:00–12:00 is 6, not 12.

**Shortages** are segments where the peak exceeds the current capacity. A new allocation can never create one (it
is checked first); they appear when capacity drops afterwards (stock adjustment, damage, loss, a retired unit). A
stock reduction returns them as warnings, and `GET /resources/shortages` lists them with the allocations involved.

## AI run lifecycle

The API is the only caller of the AI service and the only thing the service can call. Without `AiService:BaseUrl` and
`AiService:SharedSecret` the feature is off: planning requests are stored and nothing is dispatched.

```mermaid
sequenceDiagram
    actor O as Organizer
    participant API
    participant DB as PostgreSQL
    participant AI as AI service
    O->>API: POST /events/{id}/planning-requests
    API->>DB: one transaction: request, run (Queued), outbox ai.run_requested, audit
    API-->>O: 201 aiStatus "queued", workflowId
    API->>AI: POST /v1/runs (service token, Idempotency-Key = dispatch id)
    AI-->>API: 202 accepted
    API->>DB: run Running
    AI->>API: GET /ai/context/... (event, venues, equipment, budget rules)
    AI->>API: POST /ai/runs/{id}/progress (each step)
    AI->>API: POST /ai/proposals
    API->>DB: one transaction: proposal, run AwaitingReview, outbox ai.proposal_ready
    API-->>O: live notification (also to approvers)
```

- **States:** `Queued` → `Running` → `AwaitingReview`; `Queued` or `Running` → `Failed` or `Cancelled`; `Failed` →
  `Queued` (retry). `Succeeded` and `TimedOut` exist in the schema and are not reached yet.
- **Dispatch** (`AiRunDispatcher` job, woken when the transaction commits): messages are leased, then sent outside any
  transaction. A failed call is retried with exponential backoff (10 s doubling, at most 5 minutes); after 5 attempts
  the run is `Failed` with a sanitised reason and can be retried. After 3 failures in a row nothing is sent for 1 minute
  (circuit breaker, per instance). A running run that reports nothing for 15 minutes is failed.
- **Idempotency:** each dispatch has its own id. The service accepts it once; callbacks carry it, and a callback for an
  older or cancelled dispatch gets 409 `run-not-active`, which makes the service stop. Submitting the same proposal
  again returns the stored one.
- **One active run per event:** saving a newer planning request cancels the active run and queues another. A new
  proposal supersedes older Draft proposals of the event.
- **The event status does not change.** A run only produces a proposal to read; moving the event to `Planning` would
  block the manual path while nothing can execute a proposal yet.
- **Planning (Phase 14).** The `plan` node asks the model for a typed plan (agenda, tasks, venue criteria,
  equipment needs, budget outline, assumptions, risks) from the scrubbed, delimited event data, with repair retries when
  the output fails validation. The API validates the proposal again (`ProposalValidator`: plan present and shaped,
  text limits, no links, agenda within the event, task timing, quantity and capacity bounds, currency, amounts,
  budget sum and limit) and stores each result. A valid proposal is `Validated` (`ai.proposal_ready`); a failed
  blocking rule makes it `Invalid` (`ai.proposal_invalid`, organizer only). The organizer then accepts (status
  `Approved` = accepted by the organizer; the budget outline becomes `AIProposal` budget lines when a budget exists)
  or rejects with a reason. The event status never changes and nothing is booked.
- **In the service** the graph is: collect context → plan (model) → check venue → check resources → check budget →
  assemble proposal. Only `plan` uses a model; ids, availability and prices come from the API's context. Each run has
  a time limit, a step budget and a model-call budget.

### Venue shortlist flow (Phase 15)

```mermaid
sequenceDiagram
    actor O as Organizer
    participant API
    participant AI as AI service
    O->>API: GET /events/{id}/venue-shortlist?source=rules
    API-->>O: rule-based shortlist (hard filters, deterministic score, why others were left out)
    O->>API: POST /events/{id}/venue-shortlist/runs
    API->>API: one transaction: venue run (Queued) with the closed candidate set, outbox ai.run_requested
    API->>AI: POST /v1/runs with the candidates (no database access on the service side)
    AI->>API: progress, then POST /ai/proposals with venueShortlist (soft fits only)
    API->>API: validate (ids in the set, active, still free, no model cost), rebuild entries from live venues
    API-->>O: ai.venue_shortlist_ready; GET shows ai_assisted (or rule-based plus the reason)
    O->>API: POST /events/{id}/reservations (existing hold flow, Idempotency-Key, confirmation dialog)
```

The run kind is stored in a `venue_search` step row, so no table or migration was added. A venue run never cancels
an active planning run (409 while one is active), and a venue proposal never supersedes a plan (supersession is per
kind). Accepting or rejecting a venue proposal as a plan is refused. The hold race is the Phase 06 one: venue
advisory locks and the exclusion constraint give one winner and a clean 409. Details: [ADR 0007](adr/0007-venue-agent-and-shortlist.md).

## Background jobs

Recurring work runs inside the API process as hosted services (`RecurringJobService<TJob>`), not in a separate
worker:

| Job | Default interval | Does |
|---|---|---|
| `ReleaseExpiredVenueHolds` | 1 minute | Marks Held reservations past `hold_expires_at` as Released (reason `hold_expired`), with audit and outbox `reservation.expired` |
| `ReleaseExpiredAllocationHolds` | 1 minute | Marks Held allocations past `hold_expires_at` as Released, with audit and outbox `allocation.expired` |
| `CleanupIdempotencyKeys` | 1 hour | Deletes `idempotency_keys` rows past their 24-hour expiry |
| `OutboxDispatcher` | 30 seconds (a fallback poll: it is woken as soon as outbox rows commit) | Delivers outbox messages: in-app notifications, then e-mail (see Outbox dispatcher) |
| `CleanupProcessedOutbox` | 1 hour | Deletes processed outbox rows older than `Notifications:OutboxRetention` (30 days, at least 7) |
| `AiRunDispatcher` | 30 seconds (also woken on commit) | Sends queued AI runs and fails stalled ones (see AI run lifecycle) |
| `ApprovalReminders` | 15 minutes | Writes an `approval.reminder` outbox message for each Pending approval request waiting longer than `Approvals:ReminderAfter` (24 h) since it was requested or last reminded |

- **One runner at a time**: each run takes `pg_try_advisory_xact_lock` on a key derived from the job name (first 8
  bytes of SHA-256 of `eventflow:job:<name>`). If another instance holds it, the run is skipped; the lock ends with
  the transaction, so a crashed instance never leaves it behind.
- **Batches**: a run processes `BatchSize` rows per transaction and continues while there is more, up to
  `MaxBatchesPerRun`, so one run never holds locks for long.
- **Failure**: an exception is logged and the next tick runs again; the hosted service never stops the API.
- **Configuration**: `Jobs:<Name>:Enabled`, `Interval`, `InitialDelay` (default 15 s), `BatchSize`,
  `MaxBatchesPerRun`, validated at start-up. `appsettings.json` enables every job; `appsettings.Development.json`
  disables them all except `OutboxDispatcher` and `AiRunDispatcher`, which poll every 10 minutes there and otherwise run only when woken
(a local API would otherwise keep the Neon dev database awake), and an environment variable such
  as `Jobs__ReleaseExpiredVenueHolds__Enabled=true` turns one on. At start-up the API logs
  `Recurring jobs enabled: <names>` (or `none`). Integration tests disable the jobs and run them explicitly.
- Each run logs the job name, batches, rows processed and elapsed time, never row contents.
- `OutboxDispatcher` is an `IConcurrentJob`: it takes no cluster-wide lock, so every instance runs it and they share
  the rows (`FOR UPDATE SKIP LOCKED`). It is also an `ITriggeredJob`: `OutboxKickInterceptor` wakes it in the same
  process when a transaction that wrote outbox rows commits (a rolled-back one sends nothing).

## System health

`GET /admin/system-health` answers from the instance that receives it. `JobStatusRegistry` keeps, in memory, each
recurring job's last start, finish, outcome and item count, so a restart clears it and several instances each report
their own runs (the response says so). Outbox pending and dead-letter counts and the database check come from the
shared database, so they are the same everywhere. It exposes no configuration or connection details. Persisting job
runs would need a table and is not done.

## Outbox dispatcher

Business transactions write `outbox_messages` rows next to their own changes (Phases 05–08). The dispatcher turns them
into notifications. Each batch (`BatchSize` 100) runs in one transaction:

1. Claim due messages (`processed_at IS NULL AND next_attempt_at <= now AND attempts < MaxAttempts`, oldest first)
   with `FOR UPDATE SKIP LOCKED`, so two instances never take the same row.
2. Per message, under a savepoint: `OutboxRouter` finds the recipients and the text; the user's preferences
   (channel × type, default on) decide which channels apply. In-app recipients get a `notifications` row, and every
   e-mail recipient gets their own `notification.email` outbox message (user id and notification id only, no
   address). Then `processed_at` is set.
3. A `notification.email` message reads the address and the stored text at send time and sends it through
   `IEmailSender` (Development logs it; production has no sender until Phase 19, so those messages wait and retry).
4. On failure: roll back to the savepoint, `attempts + 1`, `last_error` (sanitized, at most 500 characters),
   `next_attempt_at = now + 30 s × 2^(attempts − 1)` capped at 1 hour. After `MaxAttempts` (8) the row stays
   unprocessed as a dead letter; an unknown type is dead-lettered at once. `/health/ready` reports **Degraded**
   while dead letters exist, and the job logs their count when it changes.
5. After the commit, the new notifications and unread counts are pushed to the users' SignalR groups (`user:{id}`).

Delivery is exactly once for in-app rows (same transaction as `processed_at`). E-mail is at least once: if the
process dies after the send and before the commit, the message is sent again.

Handler map (`OutboxRouter`):

| Outbox type | Recipients | Link |
|---|---|---|
| `event.cancelled` | the registered or waitlisted user (one message each) | `/app/registrations` |
| `registration.cancelled` | the attendee | `/app/registrations` |
| `registration.promoted` | the attendee | `/app/tickets` |
| `reservation.held` | the venue's manager, or every user with `reservations.confirm` | `/admin/venues` |
| `reservation.confirmed`, `.released`, `.expired`, `.cancelled` | the event's organizer | `/organizer/events/{id}` |
| `allocation.held` | every user with `allocations.confirm` | `/admin/resources` |
| `allocation.confirmed`, `.released`, `.expired` | the event's organizer | `/organizer/events/{id}` |
| `approval.requested`, `approval.reminder` | users with the request's required role, never the organizer | `/admin/approvals` |
| `approval.decided` | the event's organizer | `/organizer/events/{id}/approvals` |
| `event.scheduled` | the event's organizer | `/organizer/events/{id}` |
| `resource.shortage_detected` | users with `allocations.confirm`, and each affected event's organizer who did not get that note | `/admin/resources/shortages`; organizers: their event |
| `notification.email` | (sends one e-mail) | |

## Push provider boundary

The outbox dispatcher applies the user's `Push` preference and, for each active device whose session is still alive,
writes one `notification.push` message (device id and notification id, no token). Handling it reads the token and
calls `IPushSender`:

| Environment | Sender | Behaviour |
|---|---|---|
| Development | `LoggingPushSender` | logs the notification id and type; nothing is delivered |
| Others | `NotConfiguredPushSender` | nothing is queued |

`InvalidToken` revokes the device; a temporary failure is an exception and the message is retried like any other.

The FCM sender (Phase 19) will replace these. Configuration keys it will need (names only; values come from the
environment or a secret store, never from the repository): `Push:Fcm:ProjectId` and `Push:Fcm:ServiceAccountJson`.
In the app, `PushTokenProvider` is the matching boundary: `NoPushTokenProvider` returns no token until Firebase is
added, so no device registers yet. iOS will also need an APNs key uploaded to Firebase.

## Mobile app

`mobile/lib` has `core` (configuration, API client, auth, router, theme), `features/<name>` (repository and screens)
and `shared`. State is Riverpod; navigation is GoRouter with a redirect guard based on the session and permissions.
The API client and models are written by hand against `openapi/v1.json` (only the endpoints the app uses). Live
notifications use a small SignalR JSON-protocol client over a WebSocket: it negotiates through the authenticated HTTP
client, reconnects with backoff (1 to 30 s) and on resume, and reloads after each connect. The camera and the hub
socket sit behind providers, so tests replace them.

### Equipment list flow (Phase 16)
`GET /events/{id}/resource-proposal` is rule-based and always works. `POST .../runs` queues a `resource_search` run (a
column on `ai_workflows`, one active run per event and kind); the dispatcher attaches the closed candidate set, the AI
service answers with `resourceProposal`, the API validates and recomputes, and the outbox sends
`ai.resource_proposal_ready`. `POST .../allocations` holds line by line through `AllocationService`; a resource manager confirms.

## AI workflow orchestration (Phase 17)

```mermaid
sequenceDiagram
    actor O as Organizer
    participant API
    participant AI as AI service
    O->>API: POST /events/{id}/planning (plan run)
    O->>API: accept plan (checkpoint: plan accepted)
    O->>API: POST /events/{id}/ai-workflow/stages [venue_search, resource_search]
    API->>AI: two independent runs; each stage can be refused or fail on its own
    O->>API: hold venue, request equipment (checkpoints, existing flows)
    O->>API: POST /events/{id}/budget-check/runs
    AI->>API: budgetAdvice (explain failing rules, rank closed fix ids)
    O->>API: POST /events/{id}/budget-check/fixes (person applies one fix)
    O->>API: submit for approval (approver sees GET /approvals/{id}/ai-assistance)
```

The orchestrator (`AiWorkflowService`) is code: fixed stage order, human checkpoints, a derived status view
(`GET /events/{id}/ai-workflow/`), start-stages and cancel-all. No stage starts by itself, AI never changes event
status, and the per-event daily cap answers 429. See [ADR 0009](adr/0009-ai-workflow-orchestration-and-budget-agent.md).

## Hardening and verification layers (Phase 18)

```mermaid
flowchart LR
    Req[Request] --> FH[ForwardedHeaders] --> HSTS[HSTS, non-Dev] --> SH[Security headers] --> NUL[NUL guard / size limits]
    NUL --> RL[Rate limiter: per-IP policies] --> Auth[JWT + stamp check] --> Perm[Permission policies] --> Svc[Services: scoped queries, 404 for unseen]
```

- **Request edge:** Kestrel limits (1 MiB body, 32 KiB headers, no `Server` header), a 400 for NUL in path or query, security
  headers on every response (including `Permissions-Policy`; `no-store` for authenticated requests), HSTS outside
  Development, per-IP rate-limit policies (ADR 0011, including QR check-in and AI run starts).
- **Data path:** list endpoints page and filter in SQL; three indexes (migration 9, ADR 0010) back the hot sorted lists;
  `GET /budgets` no longer filters in memory.
- **AI link:** `wrap_data` escapes angle brackets in every untrusted field; currency, time zone and money fields are
  shape-checked; the proposal v1 JSON schema is frozen by a snapshot test; the backend re-validates every proposal.
- **Verification:** the authorization matrix is generated from the OpenAPI document, response bodies are checked against
  that document, and CI gates coverage (backend 80 % lines per package, web v8 floors, AI service 90 %), runs axe over
  every navigation entry of every role, a Firefox and WebKit smoke, a supply-chain workflow, and the real-API specs
  against a throwaway Postgres (ADR 0012).

## Deployment view (Phase 19)

```
 browser ──https──> eventflow-web (nginx gateway: static app, /api /hubs /health proxy) ──private──> eventflow-api ──private──> eventflow-ai (no public URL, no DB)
 mobile  ──https──────────────────────────────────────────────────────────────────────────────> eventflow-api                    │
                                                                                                    eventflow-api ──TLS──> Neon PostgreSQL (runtime role)
                                                                                                    eventflow-api ──https──> Resend (e-mail, optional)
```

Single instance per service for v1.0. Start-up order inside the API: configuration safety check (Production) → schema check (fails when migrations are missing) → e-mail options
(DISABLED notice when unset) → data-protection keys from the database → hosted jobs. Health: `/health/live`, `/health/ready`. Images run as non-root and read `PORT`. Details, variables and limits:
[DEPLOYMENT.md](DEPLOYMENT.md); decisions: [ADR 0013](adr/0013-deployment-and-cookie-cors-model.md).
