# EventFlow AI — Security

Threat model, authentication/authorization, secrets management and service-to-service trust. Phase 01 baseline: no
committed secrets, configuration via environment variables/user-secrets, CORS origins from configuration. Phase 03
adds authentication and role-based access control (this document). Phase 18 extends it with a full review.

## 1. Principles

- The ASP.NET Core API is the only component that reads or writes the database, and it enforces every permission.
  Hiding UI in the web or mobile app is a convenience, never security.
- AI agents only propose. Executing a proposal needs backend validation and a human approval (later phases).
- No secret is committed. Secrets come from environment variables or `dotnet user-secrets`.
- Tokens, password hashes, refresh-token hashes and passwords are never logged or written to `audit_logs`.

## 2. Accounts (ASP.NET Core Identity)

| Setting | Value |
|---|---|
| Store | ASP.NET Core Identity (core, EF stores) on `users`, `roles`, `user_roles`, …; uuid keys; the default Identity password hasher (PBKDF2) |
| Password policy | At least 10 characters (max 128) and at least 3 of: lowercase, uppercase, digits, symbols |
| E-mail | Unique; must be confirmed before the first sign-in |
| Lockout | 5 failed sign-ins → locked for 15 minutes (applies to new and existing users) |
| Self-registration | Always creates an **Attendee** with a `user_profiles` row. Other roles are granted by an administrator. |

Account e-mails (confirmation, password reset, "already registered" notice) go through `IAccountEmailSender`:

- **Development**: the link is written to the API log at Warning level, so you can copy it. No mail is sent.
- **Any other environment**: no sender is configured yet (Phase 19). Registration answers **503**
  `email-not-configured`, and forgot-password still answers 202 but logs an error. Nothing fails silently.

No account enumeration: registering an e-mail that already exists answers the same **202** (and the owner gets a
notice e-mail), forgot-password always answers **202**, and every sign-in failure for an unknown user, a wrong
password or a locked account answers the same **401** "Invalid email or password." The only distinct answer is
**403** `email-not-confirmed`, given **only after the correct password** for an unconfirmed account. Unknown users
cost the same password-hash work as known ones.

## 3. Tokens

### Access token (JWT)

| Property | Value |
|---|---|
| Algorithm | HS256 only (other algorithms are rejected) |
| Lifetime | 15 minutes (`Jwt:AccessTokenMinutes`); clock skew 30 s |
| Issuer / audience | `Jwt:Issuer`, `Jwt:Audience`: both required and validated |
| Signing key | `Jwt:SigningKey`, at least 32 bytes. The API refuses to start without it, and the error never contains the key. Local: `scripts/dev/set-dev-secrets.ps1` |
| Claims | `sub` (user id), `email`, `name`, `role` (one per role), `perm` (one per permission), `sst` (security-stamp hash), `jti` |

`sst` is the first 16 bytes of SHA-256 of the user's security stamp (base64url), never the stamp itself.

### Refresh token

| Property | Value |
|---|---|
| Format | 256 random bits, base64url (43 characters) |
| Storage | Only the SHA-256 hash is stored (`refresh_tokens.token_hash`); the token itself is never stored or logged |
| Lifetime | 14 days (`Jwt:RefreshTokenDays`) |
| Rotation | Every refresh revokes the presented token and issues a successor in the same **family** (one family per sign-in) |
| Reuse detection | Presenting a token that was already rotated or revoked revokes the **whole family** and answers 401. It is audited as `auth.refresh_reuse_detected`. |

Rotation is atomic: the successor is inserted and the old token is revoked with a conditional update (`revoked_at IS
NULL`) in one transaction. Of two concurrent refreshes with the same token, exactly one wins, and the other counts
as reuse. The web client therefore shares one refresh between concurrent requests (and between tabs, through the
Web Locks API).

### Storage per client

| Client | Access token | Refresh token |
|---|---|---|
| Web (default) | In memory only (Zustand store). Never in localStorage or sessionStorage (the only thing stored there is the non-secret flag `eventflow.session-hint`, see below) | Cookie `ef_refresh`: `HttpOnly`, `SameSite=Strict`, `Path=/api/v1/auth`, `Secure` (except Development over plain http). Never in a response body |
| Mobile (`X-Client: mobile` header) | App memory | In the JSON body of login/refresh and sent back in the body. The mobile app stores it in secure storage (Phase 12) |

Reloading the web app runs a **silent refresh** (only when the non-secret flag `eventflow.session-hint` says a session was started in this browser; an anonymous visitor makes no refresh request and sees no 401 in the console. The flag holds no token and is removed on sign-out or when a refresh fails): the cookie is exchanged for a new access token. A 401 on any API
call triggers one shared refresh and one retry. If the refresh fails, the session is cleared and protected pages go to
sign-in.

### The mobile app

- The refresh token is the only credential stored, in `flutter_secure_storage` (Android Keystore / iOS Keychain,
  `first_unlock_this_device`). The access token lives in memory. `android:allowBackup="false"` keeps app data out of
  device backups.
- The same storage holds the offline copies of the account (`GET /me`) and of the attendee's tickets with their QR
  payloads. A QR payload admits its holder, so it is treated like a credential.
- Refreshing is **single-flight**: concurrent requests share one refresh, because a second use of a rotated token
  would end the whole session. A refused refresh (expired, revoked, reused) signs the user out and wipes the storage.
  Being offline does not sign anyone out.
- Sign-out calls the API (which also revokes this session's push registration) and then wipes the storage, even when
  the API cannot be reached.
- The app logs no requests, tokens or personal data. The hub token is sent in the `Authorization` header, never in
  the URL.
- Release builds require HTTPS; only Android debug builds allow plain HTTP, and only to `10.0.2.2` and localhost.
  There is no certificate pinning.
- The app switcher shows a blank cover; Android 13+ also gets no recents screenshot.

### Push device tokens

`device_tokens.token` is needed to send later, so it is stored as given (opaque provider token, not encrypted by the
application) and set to NULL when revoked; `token_hash` (SHA-256) is used to find it. It is never logged, audited,
put in an outbox payload or returned by the API.

### Security stamp: revoking issued access tokens

Access tokens are stateless, so each authenticated request also checks the token's `sst` against the user's current
security stamp. The check goes through an in-memory cache, so a change takes effect within at most 60 seconds
(`Jwt:SecurityStampCacheSeconds`). The cache entry is dropped immediately on the instance that made the change.
A locked or deleted user fails the check.

| Event | Security stamp | Refresh tokens |
|---|---|---|
| Logout | unchanged | this family revoked |
| Logout-all | rotated | all revoked |
| Password change / reset | rotated | all revoked |
| Admin changes the user's roles | rotated | all revoked |
| Admin locks the user | rotated | all revoked |
| Admin changes a role's permissions | rotated for every member (their tokens carry the old `perm` claims) | kept: members get the new permissions on their next refresh |
| Automatic lockout after 5 failures | unchanged (protects the account; does not sign out the real owner's sessions) | kept |

## 4. Authorization

- **Fallback policy:** every endpoint requires an authenticated user unless it is explicitly anonymous. The
  anonymous allow-list, enforced by a test that enumerates every endpoint:
  - `/health`, `/health/live`, `/health/ready`
  - `/api/v1/ping`
  - Swagger
  - `/api/v1/auth/register`, `/login`, `/refresh`, `/confirm-email`, `/forgot-password`, `/reset-password`
  - `GET /api/v1/event-categories`, `GET /api/v1/events/public`, `GET /api/v1/events/public/{slug}` (published
    events only; no organizer ids or sales figures)
- **Permissions:** the 41 permission codes (`Permissions` constants, e.g. `events.create`) match the seeded
  `permissions` table; a unit test checks this. Endpoints use `RequireAuthorization("<permission>")`. Policies are
  created on demand and check for a `perm` claim with that value.
- **Role → permission matrix:** as in [DATABASE_DESIGN.md §7](DATABASE_DESIGN.md). An integration test reads the
  matrix from that document and checks every role against every permission (6 × 41), so the code and the design
  cannot drift apart.
- **`_own` permissions:** `IResourceAuthorizer.CanAccess(ownerId, ownPermission, anyPermission)` grants access when
  the user holds the "any" permission, or the "own" permission and owns the resource. Endpoints that accept either
  use an any-of policy (`"events.read_own|events.read_any"`): the policy answers **403** to users with neither, and
  the service answers **404** for records the caller may not see, exactly like records that do not exist. Ticket,
  registration and waitlist ids are only ever resolved for their owner. A test lists every event, registration,
  venue, reservation, equipment, allocation, movement and shortage endpoint with its policy and sweeps all six roles
  against it.
- **Administration safety (409 Conflict):**
  - An administrator cannot remove their own SystemAdministrator role or lock themselves.
  - No change may leave zero active administrators (confirmed and not locked).
  - The SystemAdministrator role's permissions cannot be reduced (409). Other system roles can be edited, only with a
    reason, which is audited.
  - System roles cannot be renamed or deleted, and no endpoint does either.
  - Administrative changes are serialised with a PostgreSQL advisory lock, so two administrators cannot demote each
    other at the same time.

## 5. Abuse protection

| Endpoint | Limit per client IP |
|---|---|
| `POST /api/v1/auth/login` | 10 / minute |
| `POST /api/v1/auth/register` | 5 / minute |
| `POST /api/v1/auth/forgot-password` (and `reset-password`) | 3 / minute |
| `POST /api/v1/auth/refresh` | 30 / minute |
| `POST /api/v1/contact` (anonymous) | 3 / minute (`RateLimiting:ContactPerMinute`) |
| `GET /api/v1/events/{eventId}/attendees/export` | 5 / minute (`RateLimiting:AttendeeExportsPerMinute`) |
| `/hubs/notifications` (negotiate and connect) | 60 / minute (`RateLimiting:HubConnectionsPerMinute`) |
| `GET /api/v1/audit-logs/export` | 3 / minute (`RateLimiting:AuditExportsPerMinute`) |
| `POST /api/v1/checkins/scan` | 240 / minute (`RateLimiting:CheckInsPerMinute`) |
| AI run starts (`/venue-shortlist/runs`, `/resource-proposal/runs`, `/budget-check/runs`, `/ai-workflow/stages`, `/planning-requests`) | 30 / minute (`RateLimiting:AiRunStartsPerMinute`) |
| Everything else | global limit (`RateLimiting:PermitLimit` per `RateLimiting:WindowSeconds`) |

**Request limits (Phase 18):** bodies over 1 MiB and header blocks over 32 KiB are refused by Kestrel; a NUL character in
the path or query is a 400, and in JSON text PostgreSQL's rejection (SQLSTATE 22021 / 22P05) is mapped to a 400
`validation` problem instead of a 500. Authentication failures are logged at Warning or above only (the Information
message names the signing-key thumbprint).

Over the limit: **429** ProblemDetails (`urn:eventflow:problems:rate-limited`) with a `Retry-After` header. The limits
are configurable under `RateLimiting:*` (ADR 0011).

**Client IP behind a proxy:** `ForwardedHeaders` is applied first. `X-Forwarded-For` / `-Proto` are trusted only from
loopback and from `ForwardedHeaders:KnownProxies` / `KnownNetworks`, which are empty by default. Without trusted
proxies, a client cannot spoof its IP to escape the rate limit. Configure them when hosting is decided (Phase 19).

## 6. CORS and cookies

- Allowed origins come from `Cors:AllowedOrigins`. Credentials (the refresh cookie) are allowed for these exact
  origins only; a wildcard is rejected at startup. An array in an appsettings file wins over a comma-separated
  `Cors__AllowedOrigins` variable: `appsettings.Development.json` lists two origins, so in Development override them
  with indexed variables (`Cors__AllowedOrigins__0`, `Cors__AllowedOrigins__1`). `appsettings.json` has an empty
  array, so Docker and Production can use the comma-separated form.
- Exposed response headers: `ETag`, `Location`, `Idempotent-Replayed`, `Content-Disposition`, `Retry-After`. Request headers `If-Match` and
  `Idempotency-Key` are allowed.
- The web client sends cookies only to `/api/v1/auth/*`. Every other call carries only the Bearer token, and the
  cookie path limits the cookie to the auth endpoints anyway.
- `SameSite=Strict` stops cross-site requests from carrying the refresh cookie (CSRF on refresh/logout).
  `http://localhost:5173` and `http://localhost:5000` count as the same site, so local development works.

## 7. Audit and logging

Explicit audit events (`audit_logs`, with IP and correlation id):

| Area | Events |
|---|---|
| Account | `user.registered`, `user.email_confirmed`, `user.password_changed`, `user.password_reset` |
| Sign-in | `auth.login_succeeded`, `auth.login_failed` (reason: `unknown_user`, `wrong_password`, `locked_out`, `email_not_confirmed`), `auth.locked_out` |
| Sessions | `auth.refresh_reuse_detected`, `auth.logout`, `auth.logout_all` |
| Administration | `user.roles_changed`, `user.locked`, `user.unlocked`, `role.permissions_changed` |
| Events | `event.status_changed` (from, to, actor, reason), `event.cancelled` (counts of cancelled registrations and tickets, cleared waitlist) |
| Attendance | `registration.created`, `registration.cancelled`, `registration.promoted`, `waitlist.joined`, `waitlist.left` |
| Check-in | `checkin.scan` for **every** scan, with the event and an outcome category only: `accepted`, `invalid`, `wrong_event`, `not_valid`, `window_closed`, `duplicate` |
| Organizer | `attendees.exported` (event, row count, whether e-mails were included; never the data), `planning.request_saved` |

The audit interceptor (`Persistence:AuditEnabled=true`) also records entity changes with the acting user. Identity
tokens (`user_tokens`) and `refresh_tokens` are excluded, so no token or hash reaches `audit_logs`. Delivery records
are excluded too (Phase 09): `outbox_messages` (written with each audited business change, then marked processed)
and `notifications` (marked read by their owner). Auditing them would add a row per message and per click and copy
notification text into the audit log; the business change that caused them is audited already.

Never logged: passwords, access tokens, refresh tokens or their hashes, password hashes, security stamps, the
signing keys, ticket codes and QR payloads. The audit interceptor leaves out `tickets.code` and the idempotency
request hash and stored response. An integration test runs every auth flow and fails if any of these appears in `audit_logs` or in any
captured log line. The one exception is by design: in **Development only**, the confirmation and reset links (which
contain a single-use Identity token) are logged in place of sending an e-mail. A Phase 05 test does the same for
ticket codes, QR payloads, their MACs and the QR key (logs, `audit_logs` and `outbox_messages`).

## 8. Secrets

| Secret | Where |
|---|---|
| `Jwt:SigningKey` (and `Jwt:Issuer`, `Jwt:Audience`) | Local: user-secrets via `scripts/dev/set-dev-secrets.ps1` (64 random bytes; never printed; `-Rotate` replaces it). Docker: `Jwt__SigningKey` in the untracked `.env`. Tests: a random in-memory key per run |
| `Qr:SigningKey` | Same as the JWT key: user-secrets via `set-dev-secrets.ps1` (64 random bytes; `-Rotate -Only Qr` replaces it); Docker: `Qr__SigningKey`; tests: random per run. At least 32 bytes, or the API refuses to start |
| Connection strings, demo password | user-secrets ([NEON_SETUP.md](NEON_SETUP.md)) |

Rotating the signing key invalidates every access token immediately. Refresh tokens are not signed with it, so
signed-in web users get a new access token on their next request. Rotating the QR key invalidates every QR code
shown so far; attendees fetch a new one (`GET /tickets/{id}/qr`) and nothing is stored that needs re-signing.

## 9. Threat notes and known limits

- **XSS** can read the in-memory access token (15 minutes) but not the HttpOnly refresh cookie. The production
  CSP (§10) forbids inline and third-party scripts, which removes the usual injection routes; React escapes
  rendered text, and API error text (ProblemDetails) is shown as plain text, capped at 300 characters.
- **Stolen refresh token:** usable until the owner's next refresh. Then the reuse is detected and the whole family
  is revoked.
- **Revocation delay:** up to 60 s per API instance for access tokens after logout-all, a password change, a role
  change or a lock.
- **Data-protection keys** (they protect the Identity e-mail-confirmation and reset tokens) use the default key
  store: the user profile locally, the container file system in Docker. They are not shared between instances, and
  recreating a container invalidates unused links. Persist and share them when hosting is decided (Phase 19).
- **HSTS** is sent outside Development, on HTTPS requests only (one year, includeSubDomains; Phase 18). **HTTPS
  redirection** is left to the host that ends TLS (Phase 19). Outside Development the refresh cookie is always
  `Secure`, so it needs HTTPS.
- **No MFA or e-mail delivery yet:** out of scope for Phase 03.

## 10. Content security policy and security headers

### Web app (`frontend/security-headers.ts`)

Production policy:

```
default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:;
font-src 'self'; connect-src 'self' <API origin> <API WebSocket origin>; object-src 'none'; base-uri 'self'; form-action 'self';
frame-ancestors 'none'; manifest-src 'self'; worker-src 'self'
```

- **Scripts:** only files from the app's own origin. No inline scripts, no `eval`, no CDNs. The pre-paint theme
  script is a file (`public/theme-init.js`), not inline. `assetsInlineLimit: 0` keeps fonts and images as files.
- **Styles:** `'unsafe-inline'` is allowed for styles only. Radix (scroll lock in dialogs) and sonner (toasts) insert
  `<style>` elements at run time, and a static host cannot issue per-request nonces. Inline styles cannot run
  script; the risk left is CSS-based data exfiltration, which `connect-src`/`img-src` limit to our own origins.
- **connect-src:** the app's origin plus the API origin taken from `VITE_API_BASE_URL` at build time, and the same
  origin as `ws://`/`wss://` for the SignalR WebSocket (`webSocketOrigin()`: `https` → `wss`). No other WebSocket
  origin is allowed.
- **frame-ancestors 'none'** (plus `X-Frame-Options: DENY`): the app cannot be framed (clickjacking).

Where it comes from:

| Mode | How the policy is applied |
|---|---|
| `npm run build` | A `<meta http-equiv="Content-Security-Policy">` tag in `dist/index.html` (without `frame-ancestors`, which browsers ignore in a meta tag) |
| `npm run preview` / e2e tests | The full policy and the headers below as HTTP headers |
| `npm run dev` | Production policy plus two relaxations for hot reload: `script-src 'unsafe-inline'` (React Refresh preamble) and `ws://localhost:<port>` in `connect-src` |
| Production host (Phase 19) | Must send `productionHeaders()` as HTTP headers: CSP with `frame-ancestors`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, `X-Frame-Options: DENY`, `Permissions-Policy` |

The Playwright suite checks that the preview server sends a policy without inline or `eval` scripts and that the
pages produce no CSP violations.

### API (`backend/src/EventFlow.Api/Configuration/SecurityHeaders.cs`)

Every response, including errors, 401s and rate-limit answers:

| Header | Value |
|---|---|
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `no-referrer` |
| `Content-Security-Policy` | `default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'` (JSON needs nothing) |
| `Permissions-Policy` | camera, geolocation, microphone, payment and similar features denied (Phase 18) |
| `Cache-Control` | `no-store` when the request carried an `Authorization` header (Phase 18) |
| `Strict-Transport-Security` | outside Development, HTTPS requests only (Phase 18) |
| `Server` | not sent |

`/swagger` (Development, or `Swagger:Enabled`) gets a policy that allows Swagger UI's own scripts, styles and images
from the API origin, with `'unsafe-inline'` for Swashbuckle's inline bootstrap. Integration tests check the headers
on ping, health, 401 and unknown routes, and that Swagger UI still loads and references no external origin.


## 11. Tickets, QR codes and check-in

- **Ticket codes** are 16 random bytes (128 bits, `RandomNumberGenerator`) as 22 base64url characters, unique in
  `tickets`. The code never leaves the API: no endpoint returns it, it is not audited and not logged.
- **QR payload:** `1.<ticketId>.<eventId>.<mac>`, each part base64url, where
  `mac = HMAC-SHA256(Qr:SigningKey, "1|<ticketId>|<eventId>|<code>")`. The code is part of the signed message but
  not of the payload, so forging a payload needs both the key and the code. The version prefix allows a future
  format. The API returns only the payload (`Cache-Control: no-store`); the device draws the QR code, and no image
  is stored. Only the ticket owner can fetch it (others get 404, organizers included).
- **Scan** (`POST /checkins/scan`, organizer of the event with `checkin.perform_own_events`, or
  `checkin.perform_any`): the payload is parsed without trusting it (fixed lengths, at most 128 characters), the
  ticket is loaded, and the MAC is recomputed with the stored code and compared with
  `CryptographicOperations.FixedTimeEquals`. Unknown tickets, bad MACs and a payload whose event does not match the
  ticket's all answer the same `invalid-ticket`. Then: the right event (`wrong-event`), the check-in window, a
  Registered registration and a Valid ticket. The ticket flips to Used with a conditional `UPDATE … WHERE
  status = 'Valid'` and the `check_ins` row is inserted in the same transaction (`ux_check_ins_ticket_id` is the
  backstop), so 20 parallel scans admit exactly one person; the others get `duplicate-check-in` with the time of the
  first. The response holds only the display name and ticket type.
- **Every scan is audited** (outcome category only; failed scans are recorded after the rollback). The payload is
  never stored. The one exception: a scan for an event the caller cannot access stops at 404 before any ticket is
  looked at, like every other ownership check.
- **Venue-scoped scanning:** with `checkin.perform_any`, a system administrator may scan at any event, but a venue
  manager only at events with a Confirmed reservation at a venue they manage; any other event answers 404, the
  same as an event that does not exist. The organizer keeps `checkin.perform_own_events` for their own events.
- A screenshot of a QR code works until the ticket is used: the first scan wins, as at any door. Rotating the key
  or (in a later phase) re-issuing the code invalidates old QR codes.

## 12. Idempotency and concurrency

- `POST …/registrations` and `POST …/waitlist` require an `Idempotency-Key`. The key is stored per user in
  `idempotency_keys` with a SHA-256 hash of method, path and the bound request body, for 24 hours. A replay returns
  the stored status and body with `Idempotent-Replayed: true`; a different body is 422; a running request is 409;
  a 5xx or an unexpected exception releases the key. Keys of one user never collide with another user's.
- Edits use optimistic concurrency: the row's `xmin` is the ETag and `If-Match` is required (428/412), and the
  database re-checks it on save, so a change between read and write is never lost.
- Seat counts, waitlist positions and check-ins are protected by row locks and conditional updates, with database
  constraints as the backstop (see [SYSTEM_ARCHITECTURE.md](SYSTEM_ARCHITECTURE.md#registrations-seats-and-check-in)).
- Malformed input never reaches a handler: bodies that cannot be bound (bad JSON, non-UTC times, unknown enum names,
  numbers for money) answer 400 `bad-request`.
- Venue bookings: overlaps are rejected by an exclusion constraint and triggers under a per-venue advisory lock, so
  parallel holds of one slot produce exactly one reservation (tested with 20 parallel requests, repeatedly).
  Reservation POSTs require an `Idempotency-Key`.

## 13. Venues, reservations and background jobs

- **Venue scoping** (`VenueAccess`): `venues.manage` lets a venue manager change the venues assigned to them and
  unassigned venues; a system administrator changes every venue. The same scope applies to blocks, deleting a venue,
  and (with `reservations.confirm`) confirming, extending and releasing reservations. Outside the scope the API
  answers **403**: venues are not secret, so a 404 would hide nothing. Only `users.manage` assigns managers, and
  only to users with the VenueManager role. A venue manager who creates a venue becomes its manager. A venue an administrator creates starts unassigned (the create
  body has no manager field); the administrator then assigns one with `PUT /venues/{id}/manager`.
- **Reservations** follow the event's ownership: the organizer (`events.update_own`) holds and releases; others get
  404 for reservations of events they cannot see. `GET /reservations` needs `reservations.read_any`; a venue manager
  who is not an administrator sees only the venues they manage.
- **Availability privacy:** anyone with `venues.read` can see *when* a venue is busy, which booking needs. Only a
  caller who can manage the venue sees why: block reasons, event titles, reservation ids and organizer names. Search
  results carry no booking details at all. A conflict problem from a booking names the clashing window only; the
  event title appears only in `venue-block-conflict`, which a venue manager receives.
- **Background jobs** run as the system: the expiry job records audit rows with no actor (`actor_user_id` null) and
  reason `hold_expired`. Jobs log counts and timings, never personal data or row contents. They can be switched off
  per instance with `Jobs__<Name>__Enabled=false`.

## 14. Equipment, allocations and movements

- **Permissions** (DATABASE_DESIGN.md §7): `equipment.read` (Organizer, ResourceManager, Approver, Admin) to see the
  catalogue, units and availability; `equipment.manage` (ResourceManager, Admin) to change categories, items, units
  and stock; `allocations.read_any` (ResourceManager, Approver, Admin) for the allocation calendar, allocation
  details and the shortage report; `allocations.confirm` (ResourceManager, Admin) to confirm, extend and release any
  allocation; `movements.record` (ResourceManager, Admin) to record check-outs and returns. Venue managers and
  attendees have none of them (403).
- **Allocations** follow the event's ownership: the organizer (`events.update_own`) holds and releases allocations
  of their own events, and another organizer gets **404** for them. A resource manager may release any allocation.
- **Availability privacy:** any caller with `equipment.read` sees how many units are in use and when, which
  planning needs. Only callers with `allocations.read_any` see which allocations and events use them
  (`detailed: true`); organizers get quantities and times only. The `insufficient-stock` problem gives numbers per
  item, never other events.
- **Integrity:** stock is checked under the equipment row lock (see SYSTEM_ARCHITECTURE.md, Global lock order), so
  concurrent requests cannot oversell. The movement ledger is append-only (trigger, SQLSTATE `EF003`). Stock
  adjustments, unit changes, allocation changes and movements each write an audit row; the expiry job writes audit
  rows with no actor. Hold requests carry an `Idempotency-Key`, so a retried request never holds twice.

## 15. Budgets, approvals and separation of duties

- **Permissions** (DATABASE_DESIGN.md §7): `budgets.manage_own` (Organizer, Admin) for the budget and expenses of
  your own events; `budgets.read_any` (Approver, Admin) to read any budget; `budgets.manage_any` and
  `budget_rules.manage` (Admin); `approvals.decide_assigned` (Approver, Admin) to see and decide requests routed to
  a role you hold; `approvals.override` and `approval_policies.manage` (Admin). A budget of an event you cannot see
  answers **404**; a reader who may see it but not change it gets **403**.
- **Separation of duties.** The organizer of an event can never decide its approval request: the API answers 403
  `self-approval` before any other check, so it applies to administrators and to overrides too. The inbox never
  lists requests for the caller's own events. A request is routed to a role (copied from the matching policy when it
  is created); the API reads the caller's roles from the database at decision time, not from the token, so a role
  removed a moment ago no longer counts. One decision per approver (unique index), so one person cannot reach a
  quorum alone.
- **Overrides** need `approvals.override` and a comment, complete the approval on their own and are recorded as such:
  the decision row has `is_override = true` and the role of the caller that grants the permission, and the audit
  action is `approval.overridden` (instead of `approval.decided`) with the comment, the request and event ids and
  the resulting statuses. Rejecting or requesting changes also needs a comment.
- **Frozen numbers.** While an event is UnderReview or Approved its budget cannot change (409 `not-editable`), so an
  approver decides on the numbers the organizer submitted; scheduling locks the budget for good. Removed budget lines
  stay in the table (`removed_at`, `removed_by`) and every change writes an audit row.
- **Atomic scheduling.** Approved → Scheduled re-checks every precondition inside the transaction that locks the
  budget and changes the status, so a hold released or a rule changed in between cannot slip through; if any write
  fails nothing is committed.
- **AI boundary.** Policies already carry `appliesTo: Proposal` for Phase 17, but nothing an agent produces can
  approve or schedule an event: those steps run only through these endpoints with a human decision.

## 16. Notifications, live updates and the public site

- **Hub authentication.** `/hubs/notifications` needs the normal JWT access token. WebSockets cannot carry an
  `Authorization` header, so the token may come as the `access_token` query parameter, and only on the hub path:
  anywhere else a query token is ignored and the request answers **401** (tested). Request logs record the path
  without the query string (Serilog request logging), and `Microsoft.AspNetCore.Hosting.Diagnostics`, whose
  "Request starting" line includes the query, is kept at Warning in every environment, so the token is not logged.
  Long polling is disabled, so the token is never repeated on many polling requests.
- **Own data only.** Each connection joins only `user:{its user id}`; the hub has no client-callable methods, so a
  client cannot join another group. Notification endpoints filter by the caller, and another user's notification
  answers **404**. A test connects two users and checks that each receives only their own messages.
- **Links.** A notification `link` is app-relative and set by the server. The web app follows it only if it starts
  with a single `/` (not `//` or a scheme), so a stored link cannot send the user to another site.
- **E-mail.** E-mail outbox messages hold the user id and notification id, never the address; the address is read
  when the message is sent. `last_error` is sanitized and capped at 500 characters. In Development the e-mail
  sender logs the message instead of sending it (as for confirmation links).
- **Contact form.** Anonymous, 3 a minute per IP, validated lengths, and a hidden `website` honeypot: a filled one
  gets the same 202 but nothing is stored, so a bot learns nothing. No e-mail is sent from the form, so it cannot be
  used to send mail to third parties.
- **QR codes on the device.** The ticket page draws the QR from the payload the API returns; it is kept only in the
  TanStack Query cache in memory (not in local storage or the URL) and rendered as an SVG path (no `data:` images or
  inline script, so the CSP stays unchanged). The ticket code itself still never leaves the API (§11).
- **Public pages** show only Published events and only the fields of the public contract (no organizer details, no
  internal notes); Private events are reachable by their link but never listed.

## 17. Organizer portal and AI contract

- The attendee export omits e-mail addresses unless the caller has `attendees.read_any`, neutralizes spreadsheet
  formulas, is rate limited per IP and audited. The limiter runs before authentication, so it cannot count per user.
- Readiness and the dashboard only report; every command checks again inside its transaction.
- Proposal review and execution (`/proposals/*`) answer 501. Authorization runs first, so 401 and 403 behave as they
  will once they exist. No agent can change data (§19).
- Notification preferences list and accept only the types that apply to the caller's permissions.

## 18. Staff administration

- **Staff accounts.** `POST /users` never takes or sets a password. The account is unconfirmed; the person confirms the
  address with the e-mailed link and then sets a password through forgot-password, so the administrator never knows a
  credential. Without a configured e-mail sender the request answers 503 and nothing is created.
- **Permission editing.** The SystemAdministrator role cannot be reduced, and every other change needs a reason. Members'
  access tokens stop working within 60 s and their next refresh carries the new set.
- **Audit log access** needs `audit.read`. Entries hold no passwords, tokens or keys. The CSV export needs a date range
  (at most `Audit:MaxExportDays`), is streamed, neutralizes spreadsheet formulas, is rate limited per IP and is itself
  audited with its filters. The file contains IP addresses and actor names: treat a downloaded export as sensitive.
- **System health and overview** return counts, job names, timings and the app version: no configuration values,
  connection strings, host names or message contents. Each overview section needs its own permission.
- **The web app hides** pages and actions a role cannot use; the API checks every request regardless.

## 19. AI service

- **Identity** ([ADR 0005](adr/0005-ai-service-authentication.md)): a machine identity with two scopes,
  short-lived tokens, a secret of its own. It cannot approve, execute or call any human endpoint, and user tokens do
  not work on service endpoints.
- **No database access.** The service reads only `/ai/context` and writes only progress and proposals. Event context is
  served only while the event has an active run.
- **Prompt injection.** Text typed by users (objectives, notes) is treated as data: it is delimited in the prompt, the
  model has no tools, and its output must parse into a fixed schema. Ids, availability and prices are taken from the
  API's context, not from the model, and the API validates a proposal again before storing it. A successful injection
  can at worst produce misleading wording in a proposal that a person reads; nothing executes it.
- **Minimal data to the model provider** ([ADR 0006](adr/0006-llm-provider-strategy.md)). The model sees an
  allow-listed projection of the event; e-mail addresses, links, phone numbers and long digit runs are scrubbed
  before the call. The free tier may use prompts to improve the provider's products, so it starts only in
  Development with `AI_ALLOW_UNPAID_TIER_DATA=true` and only demo data may be planned. Check the provider's current
  terms before sending real data, and use a paid tier for it.
- **Cost and quota controls.** Token cap, per-run call budget and timeout, a daily request cap, a concurrency limit and
  capped retries with backoff; a quota failure ends the run with "AI quota reached, try later."
- **Model output is untrusted.** It parses into a typed plan, is cleaned (links, HTML, markdown links), is validated
  again by the backend rule by rule and stored with the results. Only an organizer's explicit Accept applies anything,
  and only the budget outline, to a Draft event, audited with before and after. Reject needs a reason. The AI service
  identity cannot accept or reject.
- **Venue agent (Phase 15, [ADR 0007](adr/0007-venue-agent-and-shortlist.md)).** Venue descriptions are written by
  venue managers: untrusted text, scrubbed, truncated and delimited as data like event text. The model gets venue facts
  only (name, city, capacity, features, description), never a manager's name, e-mail, phone or any user id, and never
  prices or the deterministic score. It may only return scores for ids in the run's candidate set; the backend rejects
  unknown, duplicate, inactive or no-longer-free ids, model-supplied costs, links and markup, recomputes the ranking
  with a capped model weight (20 of 100 points) and rebuilds every fact from the live venue. Nothing is reserved by
  the agent or by viewing a shortlist; "Place hold" is the organizer's confirmed call to the existing reservation
  endpoint, which the service identity cannot reach (401).
- **Keys.** `GOOGLE_API_KEY` lives in the API's user-secrets (`scripts/dev/set-gemini-key.ps1`) and reaches the
  service process only through `run-ai-service.ps1`. It is not in the repo, logs, stored errors, API responses or
  prompts, and CI never has it. Tests provoke provider errors and check that it does not leak.
- **No prompt text or raw model output** in any API response, log or audit entry (a regression test walks the GET
  responses and checks their property names).
- **Logs** hold run ids, steps, timings and sanitised errors: no tokens, keys, prompts or model output.
- **Exposure:** `/health/live` and `/health/ready` are open and say nothing about the inside. The service is meant for
  an internal network only.
- **Resource agent (Phase 16, [ADR 0008](adr/0008-resource-agent-and-equipment-list.md)).** Equipment descriptions are
  staff-written, untrusted text, scrubbed and sent as delimited data. The model sees no prices, may choose only supplied
  items, and a model-supplied cost fails intake. The quantity is clamped to a backend band. The service identity cannot
  call the allocation endpoints (401/403); only the organizer who owns the event can request holds, each line through
  the existing allocation service (lock order, stock check, audit), and only a resource manager confirms.

## 20. Budget agent and AI workflow (Phase 17)

- Budget item names and notes are organizer text: untrusted, scrubbed and delimited as data in the prompt. The model
  has no tools and cannot see other events.
- The model has **no authority over compliance**. Rule results, fix candidates, effects and totals are computed by the
  backend; intake rejects any new fix, number, cost, rule result or verdict, and unknown or duplicate ids. A successful
  injection can at worst change the wording of an explanation a person reads.
- Fix application needs `budgets.manage_own` on the owner's own event, an `Idempotency-Key`, and re-checks that the
  budget has not changed (409 `stale-fix`). Approvers see the AI panel (`approvals.decide_assigned`, visibility as the
  approval itself); it states that the backend's rule results are the only verdict. The organizer never decides their
  own request.
- Orchestration endpoints are owner-only (`planning.submit_own`) and never change event status. Per-event cap:
  429 `ai-event-cap`. Cancel-all never touches bookings.
- No prompts or raw model output are stored, logged or returned.

## 21. Phase 18 review

The hardening review, its tests and the findings table are in [SECURITY_REVIEW.md](SECURITY_REVIEW.md). Rate-limit policy: ADR 0011.

## 22. Production deployment (Phase 19)

See [DEPLOYMENT.md](DEPLOYMENT.md), [RUNBOOK.md](RUNBOOK.md), [ADR 0013](adr/0013-deployment-and-cookie-cors-model.md).

- **Refuse unsafe configuration.** In Production the API stops at start-up with a list of setting names (never values) for: a missing, short, placeholder or low-entropy
  JWT key; a QR key under 32 bytes or equal to the JWT key; dev-looking issuer/audience; a missing connection string; empty, non-https or localhost CORS origins; a non-https
  `App:PublicWebUrl`; an AI secret that is missing, short or equal to another key; Swagger enabled; demo seeding configured; no trusted proxies; invalid cookie or e-mail options.
  The AI service refuses a missing backend URL/secret and the free Gemini tier. A schema behind the code stops the API; migrations are never applied by the app.
- **Cookie and CORS.** The web app and API are served from one origin by the gateway, so the refresh cookie stays `HttpOnly; Secure; SameSite=Strict` (ADR 0013). `SameSite=None` is possible
  by configuration only and forces `Secure`. CORS is an exact https allow-list.
- **Proxy.** `X-Forwarded-*` is honoured only from configured proxies/networks; the client IP used by rate limits and audit is the real client's. HSTS is sent outside Development.
- **Headers on the web host.** CSP (with `frame-ancestors 'none'`), nosniff, Referrer-Policy, X-Frame-Options and Permissions-Policy are generated from `frontend/security-headers.ts`
  for the gateway (`security-headers.conf`) and for static hosts (`_headers`). Source maps are not published.
- **First administrator.** `create-admin` (run by a human with the owner connection string): hidden password prompt, never an argument, never logged or audited; refuses when an administrator exists; email taken/weak passwords refused.
- **E-mail.** Resend over HTTPS with per-attempt timeout and bounded retries; the key is never logged (tested); a half configuration is refused; without a sender e-mail is DISABLED and visible to the admin.
- **Data-protection keys** are stored in the database (unencrypted; anyone with database read access is already inside the trust boundary).
- **Secrets.** None in the repository, workflows, Dockerfiles or the blueprint (`sync: false` / generated by the host / GitHub secrets). Rotation steps: RUNBOOK §4.
- **Residual risks:** single instance (no SignalR backplane, in-memory rate limiter), proxy address ranges to be verified on the host, unencrypted data-protection keys, no push (FCM) in v1.0.

## 23. Review before 1.0 (Phase 20A)

What was re-checked and what changed. Findings from Phase 18 ([SECURITY_REVIEW.md](SECURITY_REVIEW.md)) stay closed.

- **Session hint.** The web client stores `eventflow.session-hint=1` (no token, no user data) so it only tries the cookie refresh when a session existed. It grants nothing: a forged flag costs one refresh request that the server refuses.
- **QA accounts.** The `qa-users create|disable` operator command needs the owner connection string in the operator's shell and the database host typed again (`--confirm-host`). Passwords are random (28 characters), written once to an owner-only file outside any git work tree, and never printed, logged or audited. `disable` only touches `@eventflow-qa.test` accounts, locks them out permanently and revokes their refresh tokens. It is not an API endpoint. The QA suite refuses hosts not in `QA_ALLOWED_HOSTS`, mutates only with `QA_ALLOW_WRITES=1`, and scrubs passwords from its report and Playwright artifacts. Residual: a run with writes creates (then cleans up) data on the target.
- **`neon-setup.ps1 -Production`.** Needs an explicit secrets store (`-SecretsId`), refuses the development store and any host equal to the development host, requires typing `production`, and never writes the development store. The runtime password exists only in the chosen store: copy it to the host, then clear the store; never paste the output of `dotnet user-secrets list`.
- **Dependencies.** At the end of 20A: `npm audit` (high and critical), `dotnet list package --vulnerable --include-transitive` and `pip-audit` report nothing, and the frontend licence check passes. The NuGet licence check was not run locally (CI runs it). A major that would add a known-vulnerable package (`Serilog.AspNetCore` 11 via `System.Text.Json` 11) is held back ([ROADMAP_V1_1.md](ROADMAP_V1_1.md)).
- **Secret scanning.** gitleaks over the full history and the tracked working tree reports nothing. It had flagged two matches, both the development user-secrets **store id** (the `UserSecretsId` GUID, public in `EventFlow.Api.csproj`, a folder name that unlocks nothing) in `scripts/db/neon-setup.ps1` and its test. `.gitleaks.toml` now has one allow-list entry that applies only when **both** the match is exactly that GUID **and** the file is one of those two paths (`condition = "AND"`). Checked with scratch files: a fake key in another path, the GUID in another path, and a fake key inside the allowed test file are all still detected. No wildcard path and no rule was disabled.
- **Mobile release signing** reads `android/key.properties` (git-ignored) or falls back to the debug key; the upload key must never be committed.
- **Residual risks (accepted for 1.0, see [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md)):** single instance, in-memory rate limiter, unencrypted data-protection keys in the database, no push, e-mail disabled until a sender is verified, live AI not run by the assistant, mobile hardware checks pending.
