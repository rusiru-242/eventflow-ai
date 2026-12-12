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
| Public site | `/`, `/events`, `/events/:slug`, `/features`, `/about`, `/contact` | Everyone | Phase 09 (home page live) |
| Authentication | `/login`, `/register`, `/register/check-email`, `/confirm-email`, `/forgot-password`, `/reset-password` | Everyone | Phase 03 |
| Attendee portal | `/app/...` | Any signed-in user | Phase 09 |
| Organizer portal | `/organizer/...` | `events.create` or `events.read_own` | Phase 10 (AI pages 13–17) |
| Admin portal | `/admin/...` | Any staff permission; each page needs its own | Phase 11 |
| Account | `/me` | Any signed-in user | Phase 03 |

The three portals, their pages and the permission each page needs are data in `src/app/navigation.ts`. The same
data builds the routes, the sidebar, the portal switcher and the breadcrumbs, so a page cannot appear in the
navigation without its guard. Pages that later phases build show a "This page is built in Phase NN" placeholder,
never sample data.

Guards (UI convenience only; the API enforces every permission):

1. `ProtectedRoute`: no session → `/login?returnTo=<path>`.
2. `RequirePermissions` per portal and per page: missing permission → the 403 page at the same URL.
3. Unknown URL → 404 page. A render error → the route error page.

After sign-in the user goes to `returnTo` if given, otherwise to `/portal`, which redirects to the home portal:
staff → `/admin`, organizer → `/organizer`, everyone else → `/app`.

### Code splitting

Every page and layout is a lazy chunk (`src/app/lazy-page.ts`); vendors are split into `react`, `radix`, `forms`
and `vendor` chunks. After a successful sign-in the portal chunks are prefetched. No chunk may exceed 500 kB
(Vite's warning limit). `/dev/ui` is imported only under `import.meta.env.DEV`, so production builds leave it out.

### Security in the browser

The production build ships a strict Content Security Policy and the host must send the matching headers
([SECURITY.md §10](SECURITY.md#10-content-security-policy-and-security-headers)). The access token stays in memory,
and the refresh token is an HttpOnly cookie the browser script cannot read.

## Event lifecycle

Every status change goes through `EventStatusChanger` (Infrastructure): it locks the event row, checks the
transition table in `EventStateMachine` (Domain) for the transition and for who may trigger it, runs the guards,
then updates the event and writes `event_status_history` and an audit entry in **one transaction**. Illegal
transitions answer 409 `invalid-transition`. Cancelling also cancels every active registration and ticket, sets
`sold` to 0, deletes the unpromoted waitlist entries and queues one `event.cancelled` outbox message per affected
user, in the same transaction.

Solid arrows are available through `POST /api/v1/events/{id}/transitions` in Phase 05. Dashed arrows exist in the
table but are run by later phases (planning agent, approvals); the API answers 409 `transition-not-available`.

```mermaid
stateDiagram-v2
    [*] --> Draft : POST /events
    Draft --> Cancelled : organizer / admin
    Scheduled --> Published : organizer / admin (guard dates, visibility, ticket type)
    Scheduled --> Cancelled : organizer / admin
    Published --> Cancelled : organizer / admin (cascade)
    Published --> Completed : organizer / admin / system (guard ended)

    Draft --> Submitted : later (Phase 13)
    Submitted --> Planning : later, system
    Planning --> ProposalReady : later, system
    Planning --> PlanningFailed : later, system
    PlanningFailed --> Planning : later
    PlanningFailed --> Draft : later
    ProposalReady --> UnderReview : later
    UnderReview --> Approved : later, system (Phase 08)
    UnderReview --> ChangesRequested : later, system
    UnderReview --> Rejected : later, system
    ChangesRequested --> Submitted : later
    ChangesRequested --> Draft : later
    Approved --> Scheduled : later, system

    Completed --> [*]
    Cancelled --> [*]
    Rejected --> [*]

    classDef later stroke-dasharray: 4 4
    class Submitted,Planning,PlanningFailed,ProposalReady,UnderReview,ChangesRequested,Approved later
```

Mermaid state diagrams cannot dash individual arrows, so the statuses that are only reached through later-phase
transitions are drawn dashed, and those arrows are labelled "later". The table, with the actor of each
transition, is the source of truth: `backend/src/EventFlow.Domain/Events/EventStateMachine.cs` (unit-tested).

| From | To | Triggered by | API in Phase 05 |
|---|---|---|---|
| Draft | Submitted | organizer, admin | no (planning, Phase 13) |
| Draft | Cancelled | organizer, admin | **yes** |
| Submitted | Planning | system | no |
| Planning | ProposalReady / PlanningFailed | system | no |
| PlanningFailed | Planning | organizer, system | no |
| PlanningFailed | Draft | organizer, admin | no |
| ProposalReady | UnderReview | organizer, system | no |
| UnderReview | Approved / ChangesRequested / Rejected | system (approval decisions, Phase 08) | no |
| ChangesRequested | Submitted / Draft | organizer, admin | no |
| Approved | Scheduled | system | no |
| Scheduled | Published | organizer, admin | **yes** |
| Scheduled | Cancelled | organizer, admin | **yes** |
| Published | Completed | organizer, admin, system | **yes** |
| Published | Cancelled | organizer, admin | **yes** |

Guards: Approved, Scheduled and Published need both dates; Published also needs a visibility and at least one
ticket type whose sales end no later than the event; Completed needs the event to have ended.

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
