# EventFlow AI — API Documentation

Endpoints, versioning, error format and authentication. Swagger UI is at `/swagger` (Development, or with
`Swagger__Enabled=true`); use **Authorize** with `Bearer <accessToken>`. Ready-made request collections are in
[`backend/src/EventFlow.Api/requests/`](../backend/src/EventFlow.Api/requests/) (`auth.http`, `events.http`).

The OpenAPI document is committed as
[`backend/src/EventFlow.Api/openapi/v1.json`](../backend/src/EventFlow.Api/openapi/v1.json). A backend test fails
when it differs from the running API (`UPDATE_OPENAPI=1 dotnet test --filter OpenApiDocumentTests` rewrites it).
The web app generates its types from it (`npm run gen:api` in `frontend/`); CI fails when they are stale.

## Conventions

| Topic | Rule |
|---|---|
| Base path | `/api/v1/...` (URL-segment versioning). Health checks are unversioned |
| Format | JSON, camelCase. Enums are their names (`"Published"`), never numbers |
| Times | **UTC only**, ISO-8601 with an explicit `Z` or `+00:00` (`2027-03-01T09:30:00Z`). Input without an offset or with another offset is rejected with 400 `bad-request`; it is never guessed. Responses always end in `Z`. Events also carry their IANA `timeZone` (e.g. `Asia/Colombo`) for display |
| Money | A **string** with up to two decimals in requests (`"1500"`, `"1500.50"`) and exactly two in responses (`"1500.00"`), next to an ISO 4217 `currency`. Never a JSON number (no floating point). Ticket prices are in the platform currency, `system_settings.currency.default` (LKR) |
| Paging | `?page=1&pageSize=20`: `page` ≥ 1, `pageSize` 1–100 (default 20). Response `{ items, page, pageSize, totalCount, totalPages }`. Out of range → 400 |
| Sorting | `?sort=field` or `?sort=field:asc` or `:desc`, from an allow-list per endpoint (listed below). Anything else → 400 |
| Authentication | `Authorization: Bearer <accessToken>` on every endpoint except the anonymous allow-list below |
| Errors | [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) ProblemDetails (`application/problem+json`). `type` is `urn:eventflow:problems:<slug>`. Validation errors (400) carry `errors: { "<camelCaseField>": ["message"] }`. Domain errors may add fields (for example `waitlistAvailable`, `allowed`, `problems`, `checkedInAt`) |
| Concurrency | Records you can edit return a strong `ETag: "<version>"` (also `version` in the body). Send it back as `If-Match`: missing → **428** `precondition-required`, stale or weak → **412** `precondition-failed` |
| Idempotency | `POST …/registrations` and `POST …/waitlist` require `Idempotency-Key` (1–100 printable ASCII characters, a UUID per operation). Keys are per user and kept 24 h. Same key and same request → the stored response is replayed with `Idempotent-Replayed: true` (also stored 4xx answers such as `sold-out`). Same key, different request → **422** `idempotency-key-mismatch`. Same key while the first request runs → **409** `idempotency-in-flight`. A 5xx releases the key |
| Ownership | A record you are not allowed to see answers **404**, the same as one that does not exist, so ids of other people's events, tickets or registrations cannot be probed. **403** means you lack the permission for the endpoint itself |
| Rate limits | 429 `rate-limited` with `Retry-After` (seconds); see [SECURITY.md §5](SECURITY.md#5-abuse-protection) |

CORS exposes `ETag`, `Location` and `Idempotent-Replayed` to the web app.

Common status codes: **401** without a valid access token (missing, expired, or revoked through the security
stamp). **403** when signed in without the required permission. **409** for a business-rule conflict.

### Problem types

| Slug | Status | When |
|---|---|---|
| `bad-request` | 400 | The body or a query value could not be read (malformed JSON, non-UTC time, unknown enum name); `detail` says which |
| `validation` | 400 | Field rules (`errors`) |
| `idempotency-key-required` | 400 | Missing or malformed `Idempotency-Key` |
| `forbidden` | 403 | Signed in and allowed to see the event, but not to make this change (e.g. cancel without `events.cancel_own`) |
| `not-found` | 404 | Does not exist, or is not yours |
| `invalid-transition` | 409 | The status change is not in the table (`allowed` lists the valid targets) |
| `transition-not-available` | 409 | The transition exists but runs through another endpoint (`use` names it: submit-for-approval, approval decisions, schedule) or a later phase |
| `budget-exists` | 409 | The event already has a budget |
| `budget-locked` | 409 | The budget was locked when the event was scheduled |
| `expenses-not-allowed` | 409 | Expenses are recorded only once the event is Scheduled, Published or Completed |
| `not-ready-for-approval` | 409 | Submission blocked (`problems`, `ruleFailures`) |
| `no-approval-policy` | 409 | No active ManualEvent policy matches the event |
| `not-ready-to-schedule` | 409 | Scheduling blocked (`pendingConfirmations`, `problems`, `ruleFailures`) |
| `approval-closed` | 409 | The approval request is no longer Pending (`status`) |
| `already-decided` | 409 | The caller already decided this request |
| `self-approval` | 403 | Deciding a request for an event you organize (also with override) |
| `transition-guard-failed` | 409 | The event is not ready (`problems` lists why: dates, visibility, ticket types, not ended yet) |
| `not-editable` | 409 | A field or ticket type that cannot change in the current status (`fields`, `editable`, `eventStatus`); also a budget while the event is UnderReview, Approved, Completed, Cancelled or Rejected |
| `duplicate-name` | 409 | Category or ticket-type name already used |
| `capacity-below-sold` | 409 | Capacity lower than the seats sold (`sold`) |
| `ticket-type-in-use` | 409 | Deleting a ticket type with sales, registrations or waitlist entries |
| `already-registered` / `already-waitlisted` | 409 | One active registration / waiting entry per user and event |
| `sold-out` | 409 | No seat left; `waitlistAvailable: true` |
| `sales-closed` | 409 | Outside the ticket type's sales window |
| `registration-closed` | 409 | The event has ended |
| `waitlist-not-available` | 409 | Seats are still available: register instead |
| `own-event` | 409 | Organizers cannot register for (or wait for) their own event |
| `not-cancellable` | 409 | Already cancelled, the event has started, the ticket was used, or the waitlist entry was promoted |
| `ticket-not-valid` | 409 | The ticket or its registration was cancelled |
| `check-in-window-closed` | 409 | Outside the check-in window, or the event is not Published |
| `duplicate-check-in` | 409 | Already checked in (`checkedInAt` is the first check-in) |
| `duplicate-code` | 409 | Venue feature or budget rule code already used |
| `feature-in-use` | 409 | Deleting a venue feature that venues still list (only a system administrator may) |
| `venue-in-use` | 409 | Deleting a venue with a confirmed reservation or an unexpired hold that ends in the future |
| `block-overlap` | 409 | The block overlaps another block of the venue |
| `venue-block-conflict` | 409 | The block overlaps an active reservation; `conflict: { from, to, eventTitle }` (the caller manages the venue) |
| `venue-conflict` | 409 | The venue is reserved for part of the window; `conflict: { from, to }` |
| `venue-blocked` | 409 | The venue is blocked for part of the window; `conflict: { from, to }` |
| `venue-inactive` | 409 | The venue is inactive (a soft-deleted venue is 404) |
| `capacity-too-small` | 409 | The venue's capacity is below the event's expected attendance (`capacity`, `expectedAttendance`) |
| `event-not-reservable` | 409 | The event is not Draft, ChangesRequested, UnderReview or Approved (`eventStatus`) |
| `reservation-exists` | 409 | The event already has an active (Held or Confirmed) reservation; release it first (`reservationId`) |
| `hold-expired` | 409 | Confirming or extending a hold whose `holdExpiresAt` has passed |
| `invalid-state` | 409 | The reservation or allocation is not in a status that allows this (e.g. releasing a released one); `allocationStatus` for allocations |
| `duplicate-sku` | 409 | Another live equipment item uses the SKU (SKUs are stored upper-case, so the check ignores case) |
| `duplicate-serial-number` | 409 | The item already has a unit with this serial number (exact match; other items may reuse it) |
| `category-in-use` | 409 | Deleting an equipment category that items still use |
| `equipment-in-use` | 409 | Deleting an item with a confirmed allocation or an unexpired hold that ends in the future (`activeAllocations`) |
| `equipment-inactive` | 409 | Allocating an inactive item (`equipmentIds`; a deleted item is 404) |
| `stock-below-zero` | 409 | A stock adjustment would take the stock below zero (`totalQuantity`) |
| `invalid-unit-status` | 409 | A unit status change that cannot be made by hand (InUse comes only from movements; Retired is final) |
| `insufficient-stock` | 409 | An item does not fit in the window; `items` lists every requested item with `requested`, `capacity`, `peakDemand`, `available`, `fits` |
| `equipment-outstanding` | 409 | Releasing an allocation while checked-out equipment has not come back (`outstanding`) |
| `unit-not-available` | 409 | Checking out a unit that is not Available (`unitStatus`) |
| `unit-not-checked-out` | 409 | Returning, damaging or losing a unit that is not checked out on this allocation |
| `movement-exceeds-allocation` | 409 | Checking out more than allocated, or returning more than is out (`allocated`, `outstanding`) |
| `idempotency-in-flight` | 409 | See Idempotency |
| `precondition-failed` / `precondition-required` | 412 / 428 | See Concurrency |
| `idempotency-key-mismatch` | 422 | See Idempotency |
| `currency-not-allowed` | 422 | A ticket price in another currency than the platform's (`currency`) |
| `invalid-ticket` / `wrong-event` | 422 | The QR payload is forged, malformed or unknown / belongs to another event |
| `not-a-venue-manager` | 422 | Assigning a venue to a user without the VenueManager role |
| `window-does-not-cover-event` | 422 | The reservation or allocation window does not include the event's dates (`eventStartsAt`, `eventEndsAt`) |
| `window-outside-reservation` | 422 | The allocation window is not inside the event's active venue reservation (`reservationFrom`, `reservationTo`) |
| `equipment-serialized` / `equipment-not-serialized` | 422 | A stock adjustment on a serialized item / a unit for a non-serialized item; also changing `isSerialized` |
| `hold-extension-limit` | 422 | The new expiry is past `Venues:MaxHoldDuration` or `Resources:MaxHoldDuration` (14 days) after the hold was created (`maxHoldExpiresAt`) |
| `invalid-rule-parameters` | 422 | Budget rule parameters do not fit the rule type (`errors`, e.g. `parameters.maxPercent`) |
| `invalid-condition` | 422 | Approval policy condition is not valid DSL (`errors`, e.g. `condition.all[0].field`) |
| `invalid-state` | 409 | A planning request for an event that is not Draft, ChangesRequested or PlanningFailed |
| `currency-not-allowed` | 422 | A planning request's budget limit is not in the platform currency |
| `ai-not-enabled` | 501 | No AI service is configured, or the action does not exist by design (`POST /proposals/{id}/execute`: AI proposals are never executed automatically) |
| `invalid-proposal` | 422 | A proposal from the AI service failed validation (`errors`) |
| `run-not-active` | 409 | A callback for a run or dispatch that is cancelled, finished or replaced |

## Anonymous endpoints (the complete list)

`GET /health`, `/health/live`, `/health/ready` · `GET /api/v1/ping` · Swagger · `POST /api/v1/auth/register`,
`/login`, `/refresh`, `/confirm-email`, `/forgot-password`, `/reset-password` · `GET /api/v1/event-categories` ·
`GET /api/v1/events/public` · `GET /api/v1/events/public/{slug}` · `POST /api/v1/contact`. Everything else requires a signed-in user. A test enumerates every endpoint and fails if anything else is anonymous.

## Auth: `/api/v1/auth`

### Web vs mobile clients

| | Web (default) | Mobile (`X-Client: mobile` header) |
|---|---|---|
| Refresh token out | `Set-Cookie: ef_refresh=…; HttpOnly; SameSite=Strict; Path=/api/v1/auth; Secure` (no `Secure` in Development over http) | `refreshToken` and `refreshTokenExpiresAt` in the body |
| Refresh token in | The cookie (the browser sends it; use `credentials: 'include'`) | `{ "refreshToken": "…" }` body |

`TokenResponse`:

```json
{ "accessToken": "eyJ…", "accessTokenExpiresAt": "2026-12-12T08:45:00+00:00", "tokenType": "Bearer",
  "refreshToken": "(mobile only)", "refreshTokenExpiresAt": "(mobile only)" }
```

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `POST /register` | `{ email, password, firstName, lastName, timeZone? }` (IANA time zone, e.g. `Asia/Colombo`) | **202** `{ message }`, also when the e-mail is already registered (the owner gets a notice instead) | 400 validation (password policy, …); 503 `email-not-configured`; 429 (5/min) |
| `POST /confirm-email` | `{ userId, token }` from the e-mail link | **204** | 400 (invalid or expired link) |
| `POST /login` | `{ email, password }` | **200** `TokenResponse` (+ cookie for web) | 401 "Invalid email or password." (also for an unknown user or a locked account); 403 `email-not-confirmed` (only after the correct password); 429 (10/min) |
| `POST /refresh` | web: none; mobile: `{ refreshToken }` | **200** `TokenResponse`; the refresh token is rotated | 401 (missing, expired or revoked; reusing an old token ends the whole session family); 429 (30/min) |
| `POST /logout` 🔒 | web: none; mobile: `{ refreshToken }` | **204**: this session's refresh tokens are revoked and the cookie is cleared | 401 |
| `POST /logout-all` 🔒 | none | **204**: every session ends; existing access tokens stop working within 60 s | 401 |
| `POST /forgot-password` | `{ email }` | **202** `{ message }`, always, whether or not the account exists | 400; 429 (3/min) |
| `POST /reset-password` | `{ userId, token, newPassword }` from the e-mail link | **204**: the password is set and every session ends | 400 (invalid link or password policy); 429 (3/min) |

🔒 = requires a Bearer token.

Links in e-mails go to the web app: `{App:PublicWebUrl}/confirm-email?userId=…&token=…` and
`/reset-password?userId=…&token=…`. The web pages call the endpoints above. In Development the links appear in the
API log (no e-mail is sent).

## Me: `/api/v1/me` (any signed-in user)

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /me` | | **200** `{ id, email, firstName, lastName, timeZone, roles: [..], permissions: [..] }` (from the database, not the token) | 401 |
| `PUT /me/profile` | `{ firstName, lastName, timeZone }` | **204** | 400 |
| `POST /me/change-password` | `{ currentPassword, newPassword }` | **204**: every session ends (sign in again) | 400 (wrong current password, policy, same as current) |
| `GET /me/dashboard` | | **200** `{ upcomingRegistrations, nextRegistrations: [registration, at most 5], validTickets, waitlistEntries, unreadNotifications, recentNotifications: [notification, at most 5] }` | 401 |
| `GET /me/notification-preferences` | | **200** `{ channels: ["InApp","Email","Push"], types: [..], items: [{ channel, type, enabled, isDefault }] }`: every channel × type that applies to the caller (attendee types for everyone, staff types by permission) with its effective setting; `isDefault` when no stored preference overrides it (the default is on) | 401 |
| `PUT /me/notification-preferences` | `{ items: [{ channel, type, enabled }] }` (`type` `*` = every type of the channel) | **200** the same shape as `GET`. Only the given pairs change | 400 (unknown channel or type, or a type that does not apply to the caller) |

### Push devices: `/api/v1/me/devices`

A registration belongs to the caller and to the sign-in session it was made in. The token is write-only: no response,
audit entry or log contains it.

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /me/devices` | | **200** `[{ id, platform, createdAt, lastSeenAt, currentSession }]`: the caller's active devices | 401 |
| `POST /me/devices` | `{ platform: "android"\|"ios", token }` (printable, at most 512 characters) | **200** the device. Idempotent: registering the same token again refreshes it | 400; 401; 429 |
| `DELETE /me/devices/{id}` | | **204** | 401; 404 (missing or another user's); 429 |

- At most 10 active devices per user; a new one replaces the one seen longest ago.
- A token registered by another account moves to the latest one (the same phone, a different user).
- `POST` and `DELETE` are limited to 20 a minute (`RateLimiting:DeviceChangesPerMinute`).
- Logout, logout-all, password change or reset, an admin lock or role change and refresh-token reuse revoke the
  registrations of the sessions they end.
- Push is a third notification preference channel. No push is delivered yet (see SYSTEM_ARCHITECTURE.md, Push
  provider boundary).

## Administration

All need the stated permission (SystemAdministrator has them all by default); otherwise **403**.

### Users: `users.manage`

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /api/v1/users?page=1&pageSize=20&search=&role=&locked=` | | **200** `{ items: [UserSummary], page, pageSize, totalCount }`; `search` matches e-mail, first or last name; `role` is a role name; `locked` is `true`/`false` | 400 (`page` ≥ 1, `pageSize` 1–100) |
| `POST /api/v1/users` | `{ email, firstName, lastName, roles: [..] }` | **201** `UserSummary`: a staff account without a password; the confirmation link is e-mailed (Development logs it) and the person then uses forgot-password | 400; 409 `email-taken`; 503 `email-not-configured` |
| `GET /api/v1/users/{id}` | | **200** `UserSummary` | 404 |
| `PUT /api/v1/users/{id}/roles` | `{ roles: ["EventOrganizer", …] }` (role names) | **204**; the user's sessions end | 400 (unknown role); 404; 409 (removing your own admin role, or the last admin) |
| `POST /api/v1/users/{id}/lock` | | **204**: locked indefinitely, sessions end | 404; 409 (yourself, or the last admin) |
| `POST /api/v1/users/{id}/unlock` | | **204** (also clears failed sign-in attempts) | 404 |

`UserSummary`: `{ id, email, firstName, lastName, emailConfirmed, isLockedOut, lockoutEnd, roles }`.

### Roles and permissions: `roles.manage`

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /api/v1/roles` | | **200** `[{ id, name, description, isSystem, permissionCount, userCount }]` | |
| `GET /api/v1/roles/{id}/permissions` | | **200** `{ roleId, roleName, permissions: [..] }` | 404 |
| `PUT /api/v1/roles/{id}/permissions` | `{ permissions: ["events.create", …], reason }` (replaces the set; `reason` is 3–500 characters and audited) | **204**; members' current access tokens stop working within 60 s and their next refresh carries the new set | 400 (unknown code, missing reason); 404; 409 (SystemAdministrator cannot lose any permission) |
| `GET /api/v1/permissions` | | **200** `[{ code, module, description }]` (41 codes) | |

Roles are the six system roles from [DATABASE_DESIGN.md §7](DATABASE_DESIGN.md). They cannot be created, renamed or
deleted through the API.

### Overview and system health: `/api/v1/admin`

| Method & path | Permission | Success |
|---|---|---|
| `GET /admin/overview` | any admin-area permission | **200** `{ usersByRole, eventsByStatus, pendingApprovals, holdsExpiring: { venue, equipment }, activeShortages, outbox: { pending, deadLetter }, recentActivity, generatedAt }`. A section the caller has no permission for is `null`. `holdsExpiring` counts holds expiring within 48 hours |
| `GET /admin/system-health` | `settings.manage` or `ai.monitor` | **200** `{ version, databaseHealthy, outbox, jobs: [{ name, enabled, intervalSeconds, lastStartedAt, lastFinishedAt, lastOutcome, itemsProcessed }], note, checkedAt }`. Job runs are those of the answering instance only |

### Audit logs: `audit.read`

| Method & path | Query | Success | Errors |
|---|---|---|---|
| `GET /audit-logs` | `actorId`, `actorType`, `action`, `entityType`, `entityId` (exact), `from`/`to` (UTC, `to` exclusive), `sort=occurredAt[:asc\|desc]`, paging | **200** page of `{ id, occurredAt, actorId, actorName, actorType, action, entityType, entityId }`, newest first | 400 |
| `GET /audit-logs/{id}` | | **200** the entry with `changes`, `ipAddress`, `correlationId` | 404 |
| `GET /audit-logs/export` | the same filters; `from` and `to` required | **200** streamed `text/csv`, oldest first; the export itself is audited (`audit.exported`) | 400 (range over `Audit:MaxExportDays`, 31); 429 (more than `RateLimiting:AuditExportsPerMinute`, 3, per IP) |

### Settings: `settings.manage`

`GET /settings` returns `[{ key, type, value, label, description, readOnly, min, max, updatedAt }]`.
`PUT /settings` takes `{ changes: [{ key, value }] }`; settings not listed stay. `GET` returns one `ETag` for the whole page
(a hash of every stored setting's key and `xmin`); `PUT` needs it as `If-Match` (**428** missing, **412** stale, checked
under an advisory lock so check and write are atomic) and answers with the new ETag. Every change is audited with the
value before and after. Unknown, read-only, repeated or
invalid values are **400**.

| Key | Type | Effect |
|---|---|---|
| `platform.name` | string, 2–60 | Footer of notification e-mails |
| `contact.email` | e-mail or empty | Contact address in notification e-mails |
| `approvals.reminder_hours` | integer, 1–168 | How long a request waits before approvers are reminded |
| `notifications.email_enabled` | boolean | Turns notification e-mails on or off platform-wide (account e-mails are always sent) |
| `currency.default` | read-only | LKR |

### Budget list: `GET /api/v1/budgets` (`budgets.read_any`)

`status`, `overLimit`, `hasBlockingFailures`, `q` (event title), paging. Each item is `{ budgetId, eventId, eventTitle,
eventStatus, status, totalLimit, planned, currency, overLimit, hasBlockingFailures, warningCount, updatedAt }`, with the
active rules run at request time.

### All events: `GET /api/v1/events` (`events.read_any`)

`q` (title), `status`, `category` (slug), `organizerId`, `from`/`to` (start, UTC),
`sort=updatedAt|startsAt|title[:asc|desc]`, paging.

### Contact messages: `contact_messages.manage`

| Method & path | Success | Errors |
|---|---|---|
| `GET /contact-messages?handled=true\|false` | **200** page, newest first | 400 |
| `POST /contact-messages/{id}/handle` | **200** the message (idempotent) | 404 |

## Event categories: `/api/v1/event-categories`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /event-categories?includeInactive=` | anonymous | | **200** `[{ id, name, slug, isActive }]`, active only (inactive too with `includeInactive=true` for `event_categories.manage`) | |
| `POST /event-categories` | `event_categories.manage` | `{ name, slug?, isActive? }` (slug defaults from the name) | **201** | 400; 409 `duplicate-name` |
| `PUT /event-categories/{id}` | `event_categories.manage` | `{ name, slug?, isActive? }` | **200** | 400; 404; 409 |

Deactivating a category keeps it on existing events; new events and edits cannot pick it.

## Events: `/api/v1/events`

`EventResponse`: `{ id, title, slug, description, status, category: { id, name, slug }, organizerId, startsAt,
endsAt, timeZone, expectedAttendance, visibility, publishedAt, cancelledAt, cancellationReason, createdAt,
updatedAt, availableTransitions: [EventStatus], version }`. `availableTransitions` lists the transitions this
caller can run now through `POST /transitions`.

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `POST /events` | `events.create` | `EventInput`: `{ title, description?, categoryId, timeZone? (IANA, default UTC), expectedAttendance?, visibility? (default Private), startsAt?, endsAt? }` (both dates or neither, end after start) | **201** Draft, `ETag`; the slug is made from the title and made unique (`-2`, `-3`, …) among live events | 400 |
| `GET /events/mine` | `events.read_own` | `status`, `sort` = `updatedAt` (default `:desc`), `createdAt`, `startsAt`, `title`; paging | **200** page of `{ id, title, slug, status, category, startsAt, endsAt, timeZone, visibility, updatedAt }` | 400 |
| `GET /events/{id}` | `events.read_own` (organizer) or `events.read_any` | | **200** `EventResponse`, `ETag` | 404 |
| `PUT /events/{id}` | `events.update_own` (organizer) or `events.update_any` | `EventInput` (replaces every field) + `If-Match` | **200**, new `ETag` | 400; 404; 409 `not-editable`; 412; 428 |
| `DELETE /events/{id}` | as PUT | `If-Match` optional | **204** soft delete | 404; 409 `not-editable` (only Draft; cancel the others); 412 |
| `POST /events/{id}/transitions` | see below | `{ to, reason? }`, `If-Match` optional | **200** `EventResponse` | 403; 404; 409 `invalid-transition`, `transition-not-available`, `transition-guard-failed`; 412 |
| `GET /events/{id}/history` | as GET | | **200** `[{ fromStatus, toStatus, changedBy, reason, changedAt }]`, oldest first (creation is the first entry) | 404 |

Editable fields by status: Draft and ChangesRequested: all. Scheduled and Published: `description` and
`visibility`. Every other status: none. A PUT that changes anything else answers 409 `not-editable` with the
`fields` it refused.

Transitions available through the API in this phase (the full table is in
[SYSTEM_ARCHITECTURE.md](SYSTEM_ARCHITECTURE.md#event-lifecycle)):

| From → to | Permission | Guard |
|---|---|---|
| Draft → Cancelled | `events.cancel_own` (organizer) or `events.update_any` | |
| Scheduled → Published | `events.publish_own` (organizer) or `events.update_any` | dates set, visibility set, at least one ticket type whose sales end no later than the event |
| Scheduled → Cancelled | as Draft → Cancelled | |
| Published → Cancelled | as Draft → Cancelled | cancels every registration and ticket, clears the waitlist, queues `event.cancelled` for each affected user |
| Published → Completed | as Scheduled → Published | the event has ended |

The approval path has its own endpoints (Phase 08, see [Budgets and approvals](#budgets-and-approvals)):
Draft/ChangesRequested → UnderReview is `POST /events/{id}/submit-for-approval`; UnderReview → Approved, Rejected or
ChangesRequested is a decision on the approval request; Approved → Scheduled is `POST /events/{id}/schedule`. Asking
for these through `/transitions` answers 409 `transition-not-available` with `use` naming the endpoint.

### Ticket types: `/api/v1/events/{eventId}/ticket-types`

`TicketTypeResponse`: `{ id, eventId, name, price, currency, capacity, sold, remaining, salesStartsAt, salesEndsAt, version }`.

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /` and `GET /{id}` | as `GET /events/{id}` | | **200** (`GET /{id}` with `ETag`) | 404 |
| `POST /` | as `PUT /events/{id}` | `{ name, price, currency?, capacity, salesStartsAt?, salesEndsAt? }` | **201** | 400 (sales must end by the event's end); 404; 409 `not-editable`, `duplicate-name`; 422 `currency-not-allowed` |
| `PUT /{id}` | as `PUT /events/{id}` | same + `If-Match` | **200** | 404; 409 `not-editable`, `capacity-below-sold`; 412; 428 |
| `DELETE /{id}` | as `PUT /events/{id}` | | **204** | 404; 409 `not-editable`, `ticket-type-in-use` |

Ticket types can be created, edited and deleted while the event is Draft, ChangesRequested, Approved or
Scheduled. Once Published, only a **higher capacity** or a **later (or open) end of sales** is accepted; nothing
can be added or deleted. Capacity never drops below `sold`.

## Public events (anonymous)

| Method & path | Query | Success | Errors |
|---|---|---|---|
| `GET /api/v1/events/public` | `q` (title/description), `category` (slug), `from`, `to` (UTC; events overlapping the range), `sort` = `startsAt`, `startsAt:desc` (default asc), paging | **200** page of `{ id, title, slug, description, category, startsAt, endsAt, timeZone, venueCity, seatsRemaining, priceFrom, currency }`: Published and Public only. `venueCity` is the city of the confirmed venue (null without one); `seatsRemaining` sums capacity − sold over its ticket types (null when there are none); `priceFrom` is the lowest ticket price and `currency` its currency (null without ticket types) | 400 |
| `GET /api/v1/events/public/{slug}` | | **200** `{ …, visibility, venueCity, ticketTypes: [{ id, name, price, currency, remaining, salesStartsAt, salesEndsAt, salesOpen, soldOut }] }`. Published events only; Private ones are reachable by their link but not listed | 404 |

No organizer ids, sold counts or internal fields are returned.

## Registrations, waitlist and tickets

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `POST /api/v1/events/{eventId}/registrations` | `registrations.create` | `{ ticketTypeId }` + `Idempotency-Key` | **201** `RegistrationResponse` (with `ticketId`) | 404 (event not Published, or ticket type of another event); 409 `already-registered`, `sold-out`, `sales-closed`, `registration-closed`, `own-event` |
| `DELETE /api/v1/registrations/{id}` | `registrations.manage_own` (yours only) | | **204**: registration and ticket cancelled, seat freed and given to the next person waiting | 404; 409 `not-cancellable` (event started, already cancelled, ticket used) |
| `POST /api/v1/events/{eventId}/waitlist` | `registrations.create` | `{ ticketTypeId }` + `Idempotency-Key` | **201** `{ id, event, ticketTypeId, ticketTypeName, position, joinedAt, promotedAt }` | 404; 409 `waitlist-not-available`, `already-waitlisted`, `already-registered`, `sales-closed`, `own-event` |
| `DELETE /api/v1/waitlist/{id}` | `registrations.manage_own` (yours only) | | **204** (deleted, audited) | 404; 409 `not-cancellable` (already promoted) |
| `GET /api/v1/me/registrations` | `registrations.manage_own` | paging | **200** page of `RegistrationResponse`, newest first | 400 |
| `GET /api/v1/me/tickets` | `registrations.manage_own` | paging | **200** page of `{ id, registrationId, event, ticketTypeName, status, issuedAt }` (never the code) | 400 |
| `GET /api/v1/me/tickets/{id}` | `registrations.manage_own` | | **200** one ticket, same shape (never the code) | 404 (missing or another user's) |
| `GET /api/v1/me/waitlist` | `registrations.manage_own` | paging | **200** page of waitlist entries, promoted ones with `promotedAt` | 400 |
| `GET /api/v1/tickets/{id}/qr` | `registrations.manage_own` (ticket owner only) | | **200** `{ ticketId, eventId, status, payload }`, `Cache-Control: no-store`; render `payload` as a QR code | 404; 409 `ticket-not-valid` (cancelled) |

`RegistrationResponse`: `{ id, event: { id, title, slug, startsAt, endsAt, timeZone }, ticketTypeId,
ticketTypeName, status, registeredAt, cancelledAt, ticketId, ticketStatus }`.

Promotion: when a seat is freed, the first waiting user (lowest `position`) who is not already registered gets a
registration and ticket in the same transaction; their entry gets `promotedAt` and an outbox message
`registration.promoted` is queued (a later phase sends the notifications).

## Attendees and check-in

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/events/{eventId}/attendees` | `attendees.read_own_events` (organizer) or `attendees.read_any` | `q` (name or e-mail), `status` (`Registered`/`Cancelled`), paging | **200** page of `{ registrationId, userId, firstName, lastName, email, ticketTypeId, ticketTypeName, status, registeredAt, cancelledAt, ticketStatus, checkedInAt }` | 400; 404 |
| `POST /api/v1/checkins/scan` | `checkin.perform_own_events` (organizer) or `checkin.perform_any` | `{ eventId, payload, deviceInfo? }` | **200** `{ ticketId, displayName, ticketTypeName, checkedInAt }` | 404 (event); 409 `ticket-not-valid`, `check-in-window-closed`, `duplicate-check-in`; 422 `invalid-ticket`, `wrong-event` |

The check-in window opens `CheckIn:OpensMinutesBeforeStart` (default 120) minutes before the start and closes
`CheckIn:ClosesMinutesAfterEnd` (default 0) minutes after the end. With `checkin.perform_any`, a system
administrator can scan at every event; a venue manager only at events with a **Confirmed** reservation at a venue
they manage (other events answer 404).

## Venues: `/api/v1/venues`

Venue managers manage the venues assigned to them and unassigned venues; system administrators manage every venue.
Venues outside a manager's scope can still be read, but changing them answers **403** (`forbidden`). A venue that
does not exist or was soft-deleted is 404. `VenueResponse.canManage` tells the UI whether to offer edit actions
(the API enforces it either way).

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/venues` | `venues.read` | `city`, `minCapacity`, `features=CODE,CODE` (all required), `active`, `sort=name\|city\|capacity\|createdAt[:asc\|desc]` (default `name`), paging | **200** page of `VenueSummary` | 400 |
| `GET /api/v1/venues/{id}` | `venues.read` | | **200** `VenueResponse` + `ETag` | 404 |
| `POST /api/v1/venues` | `venues.manage` | `VenueInput` | **201** `VenueResponse` (a venue manager who is not an administrator becomes its manager; a venue an administrator creates starts unassigned, because `VenueInput` has no manager field, and gets one with `PUT …/manager`) | 400; 422 `currency-not-allowed` |
| `PUT /api/v1/venues/{id}` | `venues.manage` (scoped) | `VenueInput` + `If-Match` | **200** `VenueResponse` | 400; 403; 404; 412; 428; 422 `currency-not-allowed` |
| `PUT /api/v1/venues/{id}/manager` | `users.manage` | `{ managerId }` (`null` unassigns), optional `If-Match` | **200** `VenueResponse` | 404; 412; 422 `not-a-venue-manager` |
| `DELETE /api/v1/venues/{id}` | `venues.manage` (scoped) | optional `If-Match` | **204** (soft delete; the slug becomes free) | 403; 404; 409 `venue-in-use` |

`VenueInput`: `{ name, description?, addressLine1, addressLine2?, city, region?, postalCode?, country (ISO 3166
alpha-2), capacity, hourlyRate, dailyRate?, currency? (platform currency), timeZone (IANA), isActive?,
features?: [{ featureId, notes? }] }`. `VenueResponse` adds `id`, `slug`, `managerId`, `canManage`,
`features: [{ id, code, name, notes }]`, `createdAt`, `updatedAt`, `version`.

### Venue features: `/api/v1/venue-features`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/venue-features` | `venues.read` | | **200** `[{ id, code, name, venueCount }]` | |
| `POST /api/v1/venue-features` | `venues.manage` | `{ code, name }` (code: `A-Z`, `0-9`, `_`) | **201** | 400; 409 `duplicate-code` |
| `PUT /api/v1/venue-features/{id}` | `venues.manage` | `{ code, name }` | **200** | 400; 404; 409 `duplicate-code` |
| `DELETE /api/v1/venue-features/{id}` | `venues.manage` | | **204** | 404; 409 `feature-in-use` (a system administrator may delete it anyway; the links go with it) |

### Blocks: `/api/v1/venues/{id}/blocks`

All block endpoints are venue-scoped (`venues.manage`; 403 outside the caller's venues).

| Method & path | Body / query | Success | Errors |
|---|---|---|---|
| `GET …/blocks` | `from`, `to` (default: the next 92 days) | **200** `[{ id, venueId, from, to, reason, createdAt }]` | 400; 403; 404 |
| `POST …/blocks` | `{ from, to, reason }` (at most 366 days) | **201** block | 400; 403; 404; 409 `block-overlap`, `venue-block-conflict` |
| `DELETE …/blocks/{blockId}` | | **204** (audited) | 403; 404 |

### Availability and search

| Method & path | Permission | Query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/venues/{id}/availability` | `venues.read` | `from`, `to` (required, at most 92 days) | **200** `AvailabilityResponse` | 400; 404 |
| `GET /api/v1/venues/search` | `venues.read` | `from`, `to` (required, at most 31 days), `minCapacity`, `features=CODE,CODE`, `city`, `sort=capacity\|name\|hourlyRate[:asc\|desc]` (default `capacity`), paging | **200** page of `{ venue: VenueSummary, price: PriceEstimate }` | 400 |

A venue is **busy** in a window when a block, a Confirmed reservation or a Held reservation whose `holdExpiresAt`
is still in the future overlaps it. Windows are half-open `[from, to)`, so back-to-back bookings do not clash.
Search returns only active venues that are free for the whole window.

`AvailabilityResponse`: `{ venueId, from, to, detailed, busy: [{ kind: Blocked|Reserved, from, to, reason,
reservationId, reservationStatus, eventId, eventTitle, organizerName }] }`. Only callers who can manage the venue
get `detailed: true` with the block reason and the event details; everyone else gets `kind`, `from` and `to`, and
the other fields are `null`.

`PriceEstimate`: `{ amount, currency, hours, days, basis: Hourly|Daily }`. `hours` is the elapsed time rounded up
to whole hours; `days` counts the calendar days the window touches in the venue's time zone. The daily price
(`dailyRate × days`) is used only when the venue has a daily rate and it is strictly cheaper than `hourlyRate ×
hours`. The price of a reservation is fixed when it is held.

```http
GET /api/v1/venues/search?from=2027-03-01T08:00:00Z&to=2027-03-01T14:00:00Z&minCapacity=200&features=PROJECTOR,STAGE
```

```json
{
  "items": [
    {
      "venue": { "id": "…", "name": "Jaffna Civic Auditorium (demo)", "slug": "demo-jaffna-civic-auditorium",
                 "city": "Jaffna", "country": "LK", "capacity": 800, "hourlyRate": "60000.00",
                 "dailyRate": "400000.00", "currency": "LKR", "timeZone": "Asia/Colombo", "isActive": true,
                 "managerId": "…", "featureCodes": ["AIR_CONDITIONING", "PA_SYSTEM", "PROJECTOR", "STAGE", "WHEELCHAIR_ACCESS"] },
      "price": { "amount": "360000.00", "currency": "LKR", "hours": 6, "days": 1, "basis": "Hourly" }
    }
  ],
  "page": 1, "pageSize": 20, "totalCount": 1, "totalPages": 1
}
```

## Reservations

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `POST /api/v1/events/{eventId}/reservations` | `events.update_own` (organizer) or `events.update_any` | `{ venueId, from, to }` + `Idempotency-Key` | **201** `ReservationResponse` (status `Held`) | 400; 404; 409 `venue-conflict`, `venue-blocked`, `capacity-too-small`, `venue-inactive`, `reservation-exists`, `event-not-reservable`; 422 `window-does-not-cover-event` |
| `GET /api/v1/events/{eventId}/reservations` | `events.read_own` (organizer), `events.read_any` or `reservations.read_any` | | **200** `[ReservationResponse]`, newest first (a venue manager sees those at their venues) | 404 |
| `GET /api/v1/reservations` | `reservations.read_any` | `venueId`, `from`+`to` (both or neither, at most 92 days, overlapping), `status`, paging | **200** page of `ReservationCalendarItem`, ordered by time; venue managers see only venues they manage | 400 |
| `POST /api/v1/reservations/{id}/confirm` | `reservations.confirm` (scoped) | | **200** status `Confirmed` | 403; 404; 409 `hold-expired`, `invalid-state` |
| `POST /api/v1/reservations/{id}/release` | `events.update_own` (organizer), `events.update_any` or `reservations.confirm` (scoped) | optional `{ reason }` (≤ 1000) | **200** status `Released` | 403; 404; 409 `invalid-state` |
| `POST /api/v1/reservations/{id}/extend-hold` | `reservations.confirm` (scoped) | `{ holdExpiresAt }` | **200** with the new `holdExpiresAt` | 400; 403; 404; 409 `hold-expired`, `invalid-state`; 422 `hold-extension-limit` |

`ReservationResponse`: `{ id, eventId, venueId, venueName, from, to, status: Held|Confirmed|Released|Cancelled,
holdExpiresAt, price, currency, confirmedAt, confirmedBy, createdAt, updatedAt }`. `ReservationCalendarItem` adds
`eventTitle`, `organizerId` and `organizerName`.

Rules:

- An event can be reserved while it is Draft, ChangesRequested, UnderReview or Approved. The window must include
  the event's dates, may be at most 31 days, and the venue must be active with a capacity of at least the event's
  expected attendance. An event has at most one active (Held or Confirmed) reservation: to move it, release the
  current one and hold another venue.
- A hold lasts `Venues:HoldDuration` (default 72 hours). The venue's manager can extend it up to
  `Venues:MaxHoldDuration` (default 14 days) after it was created, and confirm it before it expires.
- An expired hold no longer blocks the venue. The `ReleaseExpiredVenueHolds` job marks it Released (reason
  `hold_expired`) within about a minute; a booking that needs the slot releases it on the spot.
- Cancelling or deleting the event ends its reservations (Cancelled, or Released with reason `event_deleted`).
- The organizer of another event gets 404 for a reservation; a venue manager of another venue gets 403.
- Every change writes an audit row and an outbox message (`reservation.held`, `.confirmed`, `.released`,
  `.expired`, `.cancelled`); a later phase delivers the notifications.

A clash names the conflicting window, so the UI can show it:

```json
{
  "type": "urn:eventflow:problems:venue-conflict",
  "title": "The venue is already reserved for an overlapping period.",
  "status": 409,
  "conflict": { "from": "2027-03-01T10:00:00Z", "to": "2027-03-01T16:00:00Z" }
}
```

## Equipment: `/api/v1/equipment`

Equipment is read with `equipment.read` (Organizer, ResourceManager, Approver, Admin) and managed with
`equipment.manage` (ResourceManager, Admin). A deleted item is 404.

### Categories: `/api/v1/equipment-categories`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/equipment-categories` | `equipment.read` | | **200** `[{ id, name, equipmentCount }]` | |
| `POST /api/v1/equipment-categories` | `equipment.manage` | `{ name }` (≤ 100) | **201** | 400; 409 `duplicate-name` |
| `PUT /api/v1/equipment-categories/{id}` | `equipment.manage` | `{ name }` | **200** | 400; 404; 409 `duplicate-name` |
| `DELETE /api/v1/equipment-categories/{id}` | `equipment.manage` | | **204** | 404; 409 `category-in-use` |

### Items

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/equipment` | `equipment.read` | `category`, `q` (name or SKU), `active`, `serialized`, `sort=name\|sku\|createdAt\|totalQuantity\|dailyRate[:asc\|desc]` (default `name`), paging | **200** page of `EquipmentSummary` | 400 |
| `GET /api/v1/equipment/{id}` | `equipment.read` | | **200** `EquipmentResponse` + `ETag` | 404 |
| `POST /api/v1/equipment` | `equipment.manage` | `EquipmentInput` | **201** `EquipmentResponse` | 400; 409 `duplicate-sku`; 422 `currency-not-allowed` |
| `PUT /api/v1/equipment/{id}` | `equipment.manage` | `EquipmentInput` + `If-Match` (without `initialQuantity`) | **200** | 400; 404; 409 `duplicate-sku`; 412; 428; 422 `equipment-serialized`/`equipment-not-serialized` (changing `isSerialized`) |
| `DELETE /api/v1/equipment/{id}` | `equipment.manage` | optional `If-Match` | **204** (soft delete; the SKU becomes free) | 404; 412; 409 `equipment-in-use` |
| `POST /api/v1/equipment/{id}/stock-adjustments` | `equipment.manage` | `{ delta (≠ 0), reason (≤ 500) }` | **200** `{ equipment, delta, warnings }` | 400; 404; 409 `stock-below-zero`; 422 `equipment-serialized` |

`EquipmentInput`: `{ categoryId, name, sku? (letters, digits, `.`, `_`, `-`; stored upper-case; left out → a
suggestion such as `WIRELE-3FA2C1` from the name), description?, unitOfMeasure? (default `unit`), dailyRate,
currency? (platform currency), isSerialized, isActive? (default true), initialQuantity? (create only,
non-serialized items) }`. `EquipmentResponse` adds `id`, `categoryName`, `totalQuantity`, `capacity`,
`units: { available, inUse, maintenance, retired }` (serialized items only), `createdAt`, `updatedAt`, `version`.

**Stock and capacity.** A non-serialized item's stock is `totalQuantity`, changed only by stock adjustments
(audited) and by losses. A serialized item's stock is its units: `totalQuantity` counts the units that are not
Retired, and `capacity`, what can be allocated, counts the Available and InUse ones (a unit in Maintenance is
owned but cannot be allocated). For a non-serialized item `capacity = totalQuantity`.

A stock reduction may leave existing allocations short. It is allowed, and `warnings` lists the future segments
where demand now exceeds capacity: `[{ from, to, capacity, demand, shortfall }]`. The same shortages appear in
`GET /api/v1/resources/shortages`.

### Units: `/api/v1/equipment/{id}/units`, `/api/v1/equipment-units/{id}`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/equipment/{id}/units` | `equipment.read` | | **200** `[EquipmentUnitResponse]` by serial number | 404 |
| `POST /api/v1/equipment/{id}/units` | `equipment.manage` | `{ serialNumber, status?: Available\|Maintenance }` | **201** | 400; 404; 409 `duplicate-serial-number`; 422 `equipment-not-serialized` |
| `PUT /api/v1/equipment-units/{id}` | `equipment.manage` | `{ serialNumber, status }` + optional `If-Match` | **200** | 400; 404; 412; 409 `invalid-unit-status`, `duplicate-serial-number` |

By hand a unit may go Available ↔ Maintenance, or from either to Retired (final). InUse is set and cleared only by
check-out and return movements. Serial numbers are compared exactly.

### Availability

| Method & path | Permission | Query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/equipment/{id}/availability` | `equipment.read` | `from`, `to` (required, at most 92 days), `qty` (default 1) | **200** `EquipmentAvailabilityResponse` | 400; 404 |
| `GET /api/v1/equipment/availability` | `equipment.read` | `from`, `to`, `items=ID:QTY,ID:QTY` (1–50 different items) | **200** `{ from, to, fits, items: [ItemAvailability] }` | 400; 404 (`equipmentIds`) |

Demand counts Confirmed allocations and Held allocations whose `holdExpiresAt` is in the future. **`peakDemand` is
the exact peak**: the highest total of allocations that overlap at the same instant inside the window, not the sum
of everything that touches the window. Two allocations of 6 that follow each other (09:00–11:00 and 11:00–13:00)
need 6 at most, so with a stock of 10, 4 more fit for 10:00–12:00. `available = max(0, capacity − peakDemand)`, and
`fits` is `requested ≤ capacity − peakDemand`.

`EquipmentAvailabilityResponse`: `{ equipmentId, from, to, capacity, peakDemand, available, requested, fits,
detailed, segments: [{ from, to, quantity }], allocations: [{ from, to, quantity, status, allocationId, eventId,
eventTitle }] }`. `segments` is the demand profile across the window. Callers with `allocations.read_any` get
`detailed: true`; others (organizers) see quantities and times only, with `allocationId`, `eventId` and
`eventTitle` left out.

```http
GET /api/v1/equipment/availability?from=2027-03-01T10:00:00Z&to=2027-03-01T12:00:00Z&items=0193…a1:4,0193…b2:2
```

```json
{
  "from": "2027-03-01T10:00:00Z", "to": "2027-03-01T12:00:00Z", "fits": false,
  "items": [
    { "equipmentId": "0193…a1", "name": "Wireless microphone", "requested": 4, "capacity": 10, "peakDemand": 6, "available": 4, "fits": true },
    { "equipmentId": "0193…b2", "name": "LED par light", "requested": 2, "capacity": 8, "peakDemand": 7, "available": 1, "fits": false }
  ]
}
```

## Equipment allocations

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `POST /api/v1/events/{eventId}/allocations` | `events.update_own` (organizer) or `events.update_any` | `{ items: [{ equipmentId, quantity }], from, to }` + `Idempotency-Key` | **201** `AllocationSetResponse` (status `Held`) | 400; 404; 409 `insufficient-stock`, `equipment-inactive`, `event-not-reservable`; 422 `window-does-not-cover-event`, `window-outside-reservation` |
| `GET /api/v1/events/{eventId}/allocations` | `events.read_own` (organizer), `events.read_any` or `allocations.read_any` | | **200** `[AllocationResponse]`, newest first | 404 |
| `GET /api/v1/allocations` | `allocations.read_any` | `equipmentId`, `from`+`to` (both or neither, at most 92 days, overlapping), `status`, paging | **200** page of `AllocationCalendarItem`, ordered by time | 400 |
| `POST /api/v1/allocations/{id}/confirm` | `allocations.confirm` | | **200** status `Confirmed` | 404; 409 `hold-expired`, `invalid-state` |
| `POST /api/v1/allocations/{id}/release` | `events.update_own` (organizer), `events.update_any` or `allocations.confirm` | optional `{ reason }` (≤ 1000) | **200** status `Released` | 404; 409 `invalid-state`, `equipment-outstanding` |
| `POST /api/v1/allocations/{id}/extend-hold` | `allocations.confirm` | `{ holdExpiresAt }` | **200** | 400; 404; 409 `hold-expired`, `invalid-state`; 422 `hold-extension-limit` |

`AllocationResponse`: `{ id, eventId, equipmentId, equipmentName, sku, quantity, from, to, status:
Held|Confirmed|Released, holdExpiresAt, confirmedAt, confirmedBy, cost: { amount, currency, dailyRate, days,
quantity }, createdAt, updatedAt }`. `AllocationSetResponse`: `{ allocations, totalCost, currency }`.
`AllocationCalendarItem` adds `eventTitle`, `organizerId` and `organizerName`.

Rules:

- One request allocates up to 50 different items for one window, **all or nothing**: if any item does not fit,
  nothing is held and the `insufficient-stock` problem lists every item with its numbers.
- The window must start in the future and last at most 31 days. If the event has dates, the window must include
  them; if the event has an active venue reservation, the window must lie within it.
- The event must be Draft, ChangesRequested, UnderReview or Approved. Another organizer gets 404.
- A hold lasts `Resources:HoldDuration` (default 72 hours). A resource manager can extend it up to
  `Resources:MaxHoldDuration` (default 14 days) after it was created, and confirm it before it expires.
- An expired hold stops counting at once. The `ReleaseExpiredAllocationHolds` job marks it Released (outbox
  `allocation.expired`) within about a minute; a request for the same item releases it first.
- Cancelling or deleting the event releases its allocations (reason `event_cancelled` or `event_deleted`), even
  with equipment still checked out; the movements stay on record.
- **Cost estimate**: `dailyRate × days × quantity`, where `days` counts the calendar days the window touches in the
  event's time zone. It is computed when read, from the item's current rate.
- Every change writes an audit row and an outbox message (`allocation.held`, `.confirmed`, `.released`,
  `.expired`); Phase 09 delivers the notifications.

```json
{
  "type": "urn:eventflow:problems:insufficient-stock",
  "title": "Not enough stock for every item in this window.",
  "status": 409,
  "items": [
    { "equipmentId": "0193…a1", "name": "Wireless microphone", "requested": 3, "capacity": 10, "peakDemand": 2, "available": 8, "fits": true },
    { "equipmentId": "0193…b2", "name": "LED par light", "requested": 3, "capacity": 2, "peakDemand": 0, "available": 2, "fits": false }
  ]
}
```

### Movements: `/api/v1/allocations/{id}/movements`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `POST …/movements` | `movements.record` | `{ type: CheckOut\|Return\|Damaged\|Lost, quantity, equipmentUnitId?, notes? (≤ 1000) }` | **201** `{ movement, summary }` | 400; 404; 409 `invalid-state`, `movement-exceeds-allocation`, `unit-not-available`, `unit-not-checked-out` |
| `GET …/movements` | `movements.record` or `allocations.read_any` | | **200** `{ allocationId, summary, movements }` in time order | 404 |

`summary`: `{ allocated, checkedOut, returned, damaged, lost, outstanding }`, where `outstanding = checkedOut −
returned − damaged − lost`. It stays between 0 and the allocated quantity.

- **CheckOut** needs a Confirmed allocation. Return, Damaged and Lost close out what is outstanding, whatever the
  allocation's status (equipment can come back after the event was cancelled).
- **Serialized items** move one unit at a time (`equipmentUnitId`, `quantity: 1`): CheckOut needs an Available unit
  and makes it InUse; Return makes it Available, Damaged puts it in Maintenance, Lost retires it.
- **Lost** reduces stock: a non-serialized item's `totalQuantity` drops by the quantity; a serialized unit is
  retired.
- The ledger is append-only (a database trigger rejects updates and deletes).

## Shortages: `GET /api/v1/resources/shortages`

`allocations.read_any`. Query: `from`, `to` (required, at most 92 days). Answers **200** `{ from, to, items: [{
equipmentId, name, sku, capacity, segments: [{ from, to, capacity, demand, shortfall, allocations: [{
allocationId, eventId, eventTitle, quantity, status, from, to }] }] }] }`: every item whose Confirmed and live
Held allocations need more than its current capacity somewhere in the window. Shortages arise when stock goes down
after allocations were made (adjustments, damage, loss, retired units); a new allocation can never create one.

## Budgets and approvals

Phase 08 adds the manual planning path: an organizer builds a budget, submits the event for approval, approvers
decide, and the organizer schedules it once every hold is confirmed.

```
Draft ──submit──▶ UnderReview ──approve (quorum)──▶ Approved ──schedule──▶ Scheduled
  ▲                  │  │
  └─ ChangesRequested◀┘  └──reject──▶ Rejected (holds released)
```

### Money

Amounts are 2-decimal strings in the platform currency (`LKR`). A line's amount is `round(quantity × unitCost, 2)`,
half away from zero (the same as PostgreSQL `round(numeric, 2)`). Quantities have at most 2 decimals; amounts are
at most `999999999999.99`.

### Budget: `/api/v1/events/{eventId}/budget`

Who: the organizer with `budgets.manage_own`, or `budgets.manage_any`, can read and change; `budgets.read_any` can
read. A reader who may see the event but not change the budget gets 403; anyone else 404.

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET …/budget` | manage_own (organizer), read_any or manage_any | | **200** `BudgetResponse` + `ETag` | 404 (also when no budget yet) |
| `POST …/budget` | manage_own (organizer) or manage_any | `{ totalLimit }` | **201** `BudgetResponse` | 400; 403; 404; 409 `budget-exists`, `not-editable` |
| `PUT …/budget` | as POST | `{ totalLimit }` + `If-Match` | **200** | 400; 404; 409 `budget-locked`, `not-editable`; 412; 428 |
| `GET …/budget/evaluation` | as GET | | **200** `BudgetEvaluationResponse` | 404 |
| `GET …/budget/suggestions` | as POST | | **200** `{ currency, items: [BudgetSuggestion] }` | 404 |
| `POST …/budget/suggestions/accept` | as POST | `{ keys: [string] }` | **200** `BudgetResponse` | 400 (unknown key); 404; 409 `budget-locked`, `not-editable` |
| `POST …/budget/items` | as POST | `{ category, description (≤ 500), quantity, unitCost }` | **201** `BudgetItemResponse` | 400; 404; 409 `budget-locked`, `not-editable` |
| `PUT …/budget/items/{itemId}` | as POST | same + `If-Match` (item version) | **200** | 400; 404; 409; 412; 428 |
| `DELETE …/budget/items/{itemId}` | as POST | `If-Match` optional | **204** | 404; 409; 412 |
| `POST /events/{eventId}/expenses` | as POST | `{ amount, incurredAt, description, budgetItemId? }` + `Idempotency-Key` | **201** `ExpenseResponse` | 400; 404; 409 `expenses-not-allowed` |
| `GET /events/{eventId}/expenses` | as GET | paging | **200** page of `ExpenseResponse`, newest first | 404 |

`BudgetResponse`: `{ id, eventId, currency, totalLimit, status: Draft|Locked, lockedAt, lockedBy, planned, actual,
variance, remaining, unassignedActual, items, categories: [{ category, planned, actual, variance }], expenseCount,
recentExpenses (the latest 20), evaluation, createdAt, updatedAt, version }`, where `planned` is the sum of the
active lines, `actual` the sum of expenses, `variance = actual − planned`, `remaining = totalLimit − actual` and
`unassignedActual` the expenses not linked to a line.

Categories: `Venue`, `Equipment`, `Catering`, `Staffing`, `Marketing`, `Other`.

Rules:

- The budget and its lines can change while the event is Draft or ChangesRequested. While it is UnderReview or
  Approved the reviewed numbers are frozen (409 `not-editable`); once scheduled the budget is Locked (409
  `budget-locked`). Completed, Cancelled and Rejected events answer `not-editable`.
- Removing a line keeps it for the record (`removed_at`, `removed_by`, audited); it no longer counts anywhere.
- **Suggestions** come from the event's active venue reservation (`reservation:<id>`) and each active equipment
  allocation (`allocation:<id>`), priced as it is now. `existingItemId`/`existingAmount` show a line already
  created from that key; `upToDate` is true when its amount still matches. Accepting a key creates a Manual line,
  or updates the one created from the same key, with a snapshot of today's cost.
- Expenses can be recorded once the event is Scheduled, Published or Completed, also on a Locked budget. An expense
  linked to a line must use a line of this budget.
- Every change writes an audit row (`budget.created`, `budget.limit_changed`, `budget.item_added`, `.item_changed`,
  `.item_removed`, `budget.suggestions_accepted`, `budget.expense_recorded`, `budget.locked`).

### Budget rules: `/api/v1/budget-rules`

| Method & path | Permission | Body | Success | Errors |
|---|---|---|---|---|
| `GET /` | `budget_rules.manage` or `budgets.read_any` | | **200** `[BudgetRuleResponse]` | |
| `GET /{id}` | as GET | | **200** + `ETag` | 404 |
| `POST /` | `budget_rules.manage` | `{ code (≤ 100), name (≤ 200), ruleType, parameters, severity: Warning\|Blocking, isActive? }` | **201** | 400; 409 `duplicate-code`; 422 `invalid-rule-parameters` |
| `PUT /{id}` | `budget_rules.manage` | `{ name, ruleType, parameters, severity, isActive }`, `If-Match` optional | **200** | 400; 404; 412; 422 |

Rules are never deleted; set `isActive: false`. Active rules are evaluated in `code` order against `T`, the sum of
the active lines:

| `ruleType` | `parameters` | Passes when |
|---|---|---|
| `TotalWithinLimit` | `{}` | `T ≤ totalLimit` |
| `CategoryShareMax` | `{ "category": "Venue", "maxPercent": 50 }` | category total ≤ maxPercent % of T |
| `ItemAmountMax` | `{ "maxPercentOfTotal": 40 }` | every line ≤ maxPercentOfTotal % of T |
| `ContingencyMin` | `{ "category": "Other", "minPercent": 5 }` | category total ≥ minPercent % of T |

Percentages are > 0 and ≤ 100 with at most 2 decimals; unknown properties are errors. The share rules compare
`part × 100` with `percent × T` (no rounding at the boundary) and pass when `T = 0`. A failed **Blocking** rule
stops submission and scheduling; a failed **Warning** is returned and recorded with the request.
`BudgetEvaluationResponse`: `{ total, limit, currency, hasBlockingFailures, warningCount, results: [{ ruleCode,
ruleName, ruleType, severity, passed, message, details }], evaluatedAt }`.

### Approval policies: `/api/v1/approval-policies`

`approval_policies.manage` for every call.

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /` | | **200** `[ApprovalPolicyResponse]` | |
| `GET /{id}` | | **200** + `ETag` | 404 |
| `POST /` | `{ name, appliesTo: ManualEvent\|Proposal, condition, requiredRole (a role name), minApprovals (1–10), sortOrder?, isActive? }` | **201** | 400 (unknown role); 422 `invalid-condition` |
| `PUT /{id}` | same, `If-Match` optional | **200** | 400; 404; 412; 422 |

**Condition DSL.** `{}` always matches; `{ "all": [clause…] }` needs every clause; `{ "any": [clause…] }` needs one.
A clause is `{ "field", "op", "value" }`:

| Field | Type |
|---|---|
| `budget.total`, `budget.limit`, `budget.categoryTotals.<Category>` | number |
| `event.expectedAttendance`, `event.durationHours` | number |
| `event.categorySlug` | string (ordinal; slugs are lower case) |

Ops: `eq`, `ne`, `gt`, `gte`, `lt`, `lte` take a number (text fields: `eq`, `ne` with a string); `in` takes a
non-empty array. A fact the event does not have (for example no dates for `event.durationHours`) makes the clause
false. Routing picks the first **active** policy for `ManualEvent` whose condition matches, ordered by `sortOrder`,
then `name`, then `id`. The request copies the role and quorum, so later policy changes do not affect it.

```json
{ "name": "Large events", "appliesTo": "ManualEvent", "requiredRole": "EventApprover", "minApprovals": 2, "sortOrder": 10,
  "condition": { "any": [ { "field": "event.expectedAttendance", "op": "gte", "value": 500 },
                          { "field": "budget.total", "op": "gt", "value": 1000000 } ] } }
```

### Submit and schedule

| Method & path | Permission | Success | Errors |
|---|---|---|---|
| `POST /api/v1/events/{eventId}/submit-for-approval` | `events.update_own` (organizer) or `events.update_any` | **200** `{ request: ApprovalSummary, warnings, holdsExtended: [{ kind, id, from, to }] }` | 404; 409 `invalid-transition`, `not-ready-for-approval`, `no-approval-policy` |
| `POST /api/v1/events/{eventId}/schedule` | as submit | **200** `{ eventId, status: Scheduled, budgetId, budgetStatus: Locked, lockedAt, reservationId, allocationIds }` | 404; 409 `invalid-state`, `not-ready-to-schedule` |

Submit needs start and end times, an active (Held or Confirmed) venue reservation covering them, a budget with at
least one line and no Blocking failures. Venue and equipment holds are extended to `now + Approvals:ReviewHoldDuration`
(default 7 days), capped at each hold's maximum and never shortened; each extension is audited with reason
`approval_review`. Outbox: `approval.requested`.

Schedule runs in one transaction: it re-checks the dates, that the venue reservation and every active allocation are
**Confirmed** (`pendingConfirmations` lists the ones still Held), and the rules; then locks the budget, moves the event
to Scheduled and writes `event.scheduled` (audit and outbox). Nothing changes if any step fails.

**Idempotency.** Neither endpoint takes an `Idempotency-Key`: the event status makes a repeat harmless. A second
schedule call answers 409 `invalid-state` (the event is no longer Approved); a second submit answers 409
`invalid-transition`.

```json
{
  "type": "urn:eventflow:problems:not-ready-to-schedule",
  "title": "The event is not ready to be scheduled.",
  "status": 409,
  "pendingConfirmations": [ { "kind": "allocation", "id": "0193…c3", "status": "Held", "holdExpiresAt": "2027-02-20T09:00:00Z", "message": "The allocation must be confirmed." } ],
  "problems": [],
  "ruleFailures": []
}
```

### Approvals: `/api/v1/approvals`

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /` | `approvals.decide_assigned` | `status`, `mine` (default true), paging | **200** page of `ApprovalSummary`, oldest first | 400 |
| `GET /{id}` | `approvals.decide_assigned` | | **200** `ApprovalDetail` | 404 |
| `POST /{id}/decisions` | `approvals.decide_assigned` or `approvals.override` | `{ decision: Approve\|Reject\|RequestChanges, comment? (≤ 2000), override? }` | **200** `{ request, decision }` | 400; 403 `self-approval`, `forbidden`; 404; 409 `approval-closed`, `already-decided` |

`mine=true` lists requests for the caller's roles; `mine=false` (needs `approvals.override`) lists all. Neither shows
requests for events the caller organizes. `ApprovalDetail`: `{ request, decisions, event, budget, reservation,
allocations }`.

Decision rules, checked in this order:

1. **Separation of duties.** The organizer of the event can never decide its request: 403 `self-approval`, also as
   an admin and also with `override: true`.
2. A caller who holds neither the required role nor `approvals.override` gets 404.
3. `override: true` needs `approvals.override` (403) and a comment (400). Without it the caller must hold the
   required role (403).
4. Reject and RequestChanges need a comment (400). One decision per approver (409 `already-decided`).

Effects:

- **Approve** counts toward `minApprovals`; when the quorum is reached (or on an override) the request is Approved
  and the event moves to Approved.
- **RequestChanges** closes the request and moves the event to ChangesRequested; the organizer can edit and submit
  again (a new request).
- **Reject** closes the request, moves the event to Rejected and releases its venue reservation and equipment
  allocations (reason `approval_rejected`).
- Each decision writes `approval.decided` (or `approval.overridden`) to the audit log and `approval.decided` to the
  outbox. The event history row has no `changedBy` (the System actor); the audit row names the approver.

### Reminders

The `ApprovalReminders` job (`Jobs:ApprovalReminders`, every 15 minutes, batch 200) writes an `approval.reminder`
outbox message for each Pending request that has waited `Approvals:ReminderAfter` (default 24 hours) since it was
requested or last reminded. Phase 09 delivers them.

### Event approvals: `GET /api/v1/events/{eventId}/approvals`

The event's approval requests, newest first, each `{ request: <approval summary>, decisions: [..] }`. Allowed for
the event's organizer (`events.read_own`) and for `events.read_any`; anyone else gets **404**. The organizer portal
(Phase 10) uses it to show where a request stands.

## Organizer portal

| Method & path | Permission | Success | Errors |
|---|---|---|---|
| `GET /api/v1/organizer/dashboard` | `events.read_own` | **200** `{ totalEvents, eventsByStatus: [{ status, count }], upcoming: [dashboard event], pendingActions: [{ kind, eventId, eventTitle, message, dueAt, link }], registrations: { registered, checkedIn, byEvent }, generatedAt }`, the caller's own events only | |
| `GET /api/v1/events/{eventId}/readiness` | `events.read_own` (organizer) or `events.read_any` | **200** `{ eventId, status, actions: [{ action, allowed, reasons }], items: [{ key, label, ok, detail, link, requiredFor, expiresAt }], warnings, evaluatedAt, version }` | 404 |
| `GET /api/v1/events/{eventId}/attendees/export` | `attendees.read_own_events` or `attendees.read_any` | **200** `text/csv` file `attendees-{slug}.csv` | 404; 429 (more than 5 a minute per IP) |

A dashboard event is `{ id, title, slug, status, startsAt, endsAt, timeZone, registered, capacity }`. Pending action
kinds: `hold-expiring` (within 48 h), `changes-requested`, `awaiting-approval`, `awaiting-confirmations`,
`ready-to-schedule`, `ready-to-publish`.

Readiness uses the same checks the submit, schedule and publish commands run. It is read without locks, so it is a
snapshot: the command still decides.

The CSV is UTF-8 with a BOM: name, ticket type, status, registered at and checked in at (UTC). The e-mail column is
there only for `attendees.read_any`. Cells a spreadsheet would run as a formula get a leading apostrophe. Each export
is audited (`attendees.exported`).

## AI planning: contract v1

The shapes are frozen ([ADR 0004](adr/0004-ai-api-contract-v1.md)). Planning requests, runs and proposal review work;
execution arrives in Phases 15–17. The model is the Fake one unless the AI service is started with Gemini
(ADR 0006); either way proposals are suggestions. Lifecycle:
SYSTEM_ARCHITECTURE.md, AI run lifecycle.

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `POST /api/v1/events/{eventId}/planning-requests` | `planning.submit_own` (owner only) | `{ objectives, requirements: { expectedAttendance, preferredWindow?, durationHours?, format, requiredVenueFeatures?, equipmentWishes?, budgetLimit?, currency?, notes? } }` | **201** `{ eventRequest, aiStatus, workflowId }`: `queued` with the run's id, or `not-enabled` and null when no AI service is configured | 400; 404; 409 `invalid-state`; 422 `currency-not-allowed` |
| `GET /api/v1/events/{eventId}/planning-requests` | `events.read_own` or `events.read_any` | | **200** every version, newest first | 404 |
| `GET /api/v1/ai/runs` | `proposals.read_own`, `proposals.read_any` or `ai.monitor` | `status`, `eventId`, paging, `sort` | **200** page of runs (your own events' with `read_own` only); each has `tokensUsed` and `isSample` (a seeded demo definition that was never dispatched, not a run) | 400 |
| `GET /api/v1/ai/runs/{id}` | same | | **200** `{ run, steps, proposals, canCancel, canRetry }` | 404 |
| `POST /api/v1/ai/runs/{id}/cancel` | `planning.submit_own` or `ai.monitor` | | **200** the run | 404; 409 |
| `POST /api/v1/ai/runs/{id}/retry` | same | | **200** the run, `Queued` | 404; 409; 501 `ai-not-enabled` |
| `GET /api/v1/ai/workflows/{id}`, `.../steps` | `proposals.read_own` or `read_any` | | **200** | 404 |
| `GET /api/v1/proposals/{id}` | `proposals.read_own` or `read_any` | | **200** `ProposalV1` with `plan` and `validation` | 404 |
| `GET /api/v1/proposals/{id}/validation` | same | | **200** `{ proposalId, proposalVersion, valid, results: [{ ruleCode, severity, passed, message }], validatedAt }` | 404 |
| `POST /api/v1/proposals/{id}/accept` | `planning.submit_own` and `events.update_own` (owner only) | `{}` | **200** `{ proposal, applied, proposalOnly: [{ section, reason }] }`. Applies the budget outline as `AIProposal` lines of an existing, unlocked budget in the same currency; everything else is proposal-only. Status becomes `Approved` (accepted by the organizer). The event status is unchanged | 404; 403; 409 `invalid-state` (not `Validated`, or event not Draft/ChangesRequested/PlanningFailed) |
| `POST /api/v1/proposals/{id}/reject` | same | `{ reason }` (1–500 characters) | **200** `{ proposal, applied: [], proposalOnly: [] }`; status `Rejected` | 400/422; 404; 403; 409 |
| `POST /api/v1/proposals/{id}/execute` | `proposals.execute_own` or `execute_any` | `{ proposalVersion }` + `Idempotency-Key` | | **501** `ai-not-enabled` always, by design: a proposal is applied through the normal screens (accept the plan, place the hold, apply the fix), each validated by the backend |

### Venue shortlist (Phase 15)

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/events/{eventId}/venue-shortlist/` | `events.read_own` or `events.read_any` | `attendees`, `budgetSharePercent` (1-100), `feature` (repeatable, at most 10), `setupMinutes`, `teardownMinutes` (0-1440), `source` (`rules` or `latest`) | **200** `{ eventId, provenance (rule_based or ai_assisted), window, currency, attendees, budgetCeiling, entries[{ venueId, rank, name, city, capacity, featureCodes, price, fit{capacity,price,features,total}, matchedFeatures, missingFeatures, score, modelSoftFit?, reason?, caveats, availability }], exclusions{considered,booked,otherCurrency,tooSmall,tooLarge,overBudget}, note?, ai{state,runId?,proposalId?,message?}, filters, stale, computedAt }`. `source=rules` is always rule-based; otherwise the latest validated AI shortlist (availability re-checked now) when there is one. `ai.state` is `none`, `not_enabled`, `queued`, `running`, `ready`, `rejected` or `failed` | 400; 404; 409 `invalid-state` (no dates) |
| `POST /api/v1/events/{eventId}/venue-shortlist/runs` | `planning.submit_own` (owner only) | `{ attendees?, budgetSharePercent?, requiredFeatures?, setupMinutes?, teardownMinutes? }` | **202** `{ runId, candidates }` (a `venue_search` run, kind `venue_search` in `AiRunSummary`) | 404; 409 `no-candidates`, 409 `invalid-state` (event not reservable) or while another run is active; 501 `ai-not-enabled` |
| `GET /api/v1/events/{eventId}/resource-proposal/` | `events.read_own` or `events.read_any` | `attendees`, `setupMinutes`, `teardownMinutes` (0-1440), repeated `need=Category[:qty]` (at most 12), `source` (`rules` or `latest`) | **200** `{ eventId, provenance (rule_based or ai_assisted), window, currency, attendees, lines[{ needKey, label, source (plan, request, organizer), baselineQuantity, band{min,max}, items[{ equipmentId, name, quantity, capacity, peakDemand, available, shortage, dailyRate, days, lineCost, heldByEvent, reason?, caveats, substitutionNote?, availability }], alternatives[], shortage, lineTotal, status (ok, shortage, no_candidates) }], grandTotal, totalShortage, exclusions, note?, ai{state,runId?,proposalId?,message?}, filters, stale, computedAt }`. Availability is read at the exact peak of overlapping Confirmed and unexpired Held allocations | 400; 404; 409 `invalid-state` (no dates) |
| `POST /api/v1/events/{eventId}/resource-proposal/runs` | `planning.submit_own` (owner only) | `{ attendees?, setupMinutes?, teardownMinutes?, needs?[{category,quantity?,notes?}] }` | **202** `{ runId, needs, candidates }` (a `resource_search` run) | 404; 409 `no-candidates`, 409 `invalid-state` (also while another resource run is active; venue and planning runs do not block it); 501 `ai-not-enabled` |
| `POST /api/v1/events/{eventId}/resource-proposal/allocations` | `events.update_own` / `update_any`; `Idempotency-Key` required | `{ lines[{ needKey, items[{equipmentId, quantity}] }], setupMinutes?, teardownMinutes? }` | **200** `{ eventId, lines[{ needKey, outcome (held, shortage, refused), holds[], total?, problem?, message? }], held, notHeld }`. Each line is all-or-nothing and independent; holds use the Phase 07 flow (a resource manager confirms) | 400; 401; 403; 404 |

Entries carry venue facts only: no manager or contact data. `GET /ai/runs` also takes `kind` (`planning` or
`venue_search`); `AiRunSummary` has `kind` and `durationMs`. `ProposalV1.venueShortlist` is optional and additive: the
service sends `{ scores: [{ venueId, softFit (0-5), reason, caveats }], note? }`; the stored section has the entries the
API built. A venue proposal cannot be accepted or rejected as a plan (409 `invalid-state`). Holding a venue is the
existing `POST /events/{eventId}/reservations`. New notification type: `ai.venue_shortlist_ready`.

### Budget check and AI workflow (Phase 17)

| Method & path | Permission | Body / query | Success | Errors |
|---|---|---|---|---|
| `GET /api/v1/events/{eventId}/budget-check/` | `budgets.read_own` / `read_any` | `source` (`rules` or `latest`) | **200** `{ rules[{ruleCode,passed,severity,message,explanation?}], fixes[{ fix{id,kind,itemId?,effect{totalAfter,rulesPassing,fixes}}, rank?, reason?, tradeOff? }], total, provenance, ai{state,runId?,message?}, advice?, stale }`. Rule results and effects are computed by the backend | 404 |
| `POST /api/v1/events/{eventId}/budget-check/runs` | `planning.submit_own` (owner) | none | **202** `{ runId }` (a `budget_check` run) | 409 `invalid-state` (a budget run is active), 429 `ai-event-cap`, 501 `ai-not-enabled` |
| `POST /api/v1/events/{eventId}/budget-check/fixes` | `budgets.manage_own`; `Idempotency-Key` required | `{ fixId, runId? }` | **200** the applied change and the new check | 404; 409 `stale-fix` (budget changed or fix no longer valid) |
| `GET /api/v1/events/{eventId}/ai-workflow/` | `events.read_own` / `read_any` | none | **200** `{ stages[{kind,status,provenance,runId?,link}], checkpoints[], quota{used,cap,remaining,windowHours}, nextAction, hasActiveRuns, aiEnabled }` | 404 |
| `POST /api/v1/events/{eventId}/ai-workflow/stages` | `planning.submit_own` | `{ kinds[] }` (`venue_search`, `resource_search`, `budget_check`) | **200** `{ outcomes[{kind,started,runId?,problem?,message?}], workflow }`; each stage independent | 400; 404 |
| `POST /api/v1/events/{eventId}/ai-workflow/cancel` | `planning.submit_own` | none | **200** `{ cancelled, runIds }`; bookings are never touched | 404 |
| `GET /api/v1/approvals/{approvalId}/ai-assistance` | `approvals.decide_assigned` | none | **200** the event's AI runs, what people did with the output, the AI rule explanations, and a statement that backend rule results are the only verdict | 404 |

Starting any run kind can answer **429** `urn:eventflow:problems:ai-event-cap` ("AI quota reached, try later") once the
event has used `AiService:MaxRunsPerEventPerDay` runs (default 12) in 24 hours. The active-run 409 is checked first.

### Service endpoints (the AI service only)

These accept only a service token ([ADR 0005](adr/0005-ai-service-authentication.md)); a user token gets 401.

| Method & path | Scope | Notes |
|---|---|---|
| `GET /api/v1/ai/context/events/{eventId}` | `ai.read_context` | Only while the event has an active run (else 404); no personal data |
| `GET /api/v1/ai/context/venues?from&to&minCapacity&feature` | `ai.read_context` | Venues free for the window, with price estimates |
| `GET /api/v1/ai/context/equipment?from&to` | `ai.read_context` | Quantity available in the window |
| `GET /api/v1/ai/context/budget-rules` | `ai.read_context` | Active rules |
| `POST /api/v1/ai/runs/{id}/progress` | `ai.submit_proposal` | `{ dispatchId, step, percent, state, error?, failRun?, model?, tokensUsed? }`; 409 `run-not-active` means stop |
| `POST /api/v1/ai/proposals` | `ai.submit_proposal` | Proposal schema 1.0, optional `plan`; 422 `invalid-proposal`; repeating it returns the stored proposal. Response includes `status`: `Validated`, or `Invalid` when a blocking rule failed (the proposal is kept, with reasons) |

## Notifications: `/api/v1/notifications` (any signed-in user, own notifications only)

| Method & path | Query / body | Success | Errors |
|---|---|---|---|
| `GET /notifications` | `unread=true` (unread only), paging | **200** page of `{ id, type, title, body, link, data, createdAt, readAt }`, newest first | 400 |
| `GET /notifications/unread-count` | | **200** `{ unread }` | |
| `POST /notifications/{id}/read` | | **200** the notification (idempotent: reading it again keeps the first `readAt`) | 404 (missing or another user's) |
| `POST /notifications/read-all` | | **200** `{ marked, unread }` | |

The type `ai.proposal_ready` tells the organizer and approvers that a planning run produced a proposal.

`link` is app-relative (`/app/tickets`, `/organizer/events/{id}`) or null. `data` holds ids from the outbox payload
(`eventId`, `registrationId`, …), never e-mail addresses. Notifications are written by the outbox dispatcher
(SYSTEM_ARCHITECTURE.md, Outbox dispatcher) after the user's preferences are applied; reading or marking them read
pushes `unreadCountChanged` to the user's other tabs.

### Live updates: SignalR hub `/hubs/notifications`

- Authentication: the same JWT access token. Browsers cannot set headers on a WebSocket, so the hub (and only the
  hub path) also accepts it as the `access_token` query parameter; elsewhere a query token answers **401**. Negotiate
  without a token answers **401**.
- Transports: WebSockets and Server-Sent Events. Long polling is disabled.
- Each connection joins the group `user:{userId}`. Server → client messages only: `notificationCreated`
  (a notification, as above) and `unreadCountChanged` (`{ unread }`). The hub has no client-callable methods.

## Contact: `POST /api/v1/contact` (anonymous)

| Body | Success | Errors |
|---|---|---|
| `{ name, email, subject, message, website }` (`website` must be left empty) | **202** `{ status: "received" }` | 400 (validation), 429 (more than 3 a minute per IP) |

The message is stored for staff (`contact_messages`, read in the admin portal); no e-mail is sent. A
filled `website` field (a honeypot hidden from people) gets the same 202 but nothing is stored.

## Operator commands (not API endpoints)

Run by a person with the owner connection string, never over HTTP: `seed`, `create-admin`, `healthcheck`, and `qa-users create|disable` (disposable QA accounts for [QA_STAGING.md](QA_STAGING.md); `disable` locks them out for good, they are never deleted because the audit log refers to them).
