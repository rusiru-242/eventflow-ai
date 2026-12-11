# EventFlow AI — API Documentation

Endpoints, versioning, error format and authentication. Swagger UI is at `/swagger` (Development, or with
`Swagger__Enabled=true`); use **Authorize** with `Bearer <accessToken>`. A ready-made request collection is in
[`backend/src/EventFlow.Api/requests/auth.http`](../backend/src/EventFlow.Api/requests/auth.http).

Feature endpoints (events, venues, …) are added from Phase 05 onward.

## Conventions

| Topic | Rule |
|---|---|
| Base path | `/api/v1/...` (URL-segment versioning). Health checks are unversioned |
| Format | JSON, camelCase. Dates are ISO-8601 with offset (`2026-12-12T08:30:00+00:00`) |
| Authentication | `Authorization: Bearer <accessToken>` on every endpoint except the anonymous allow-list below |
| Errors | [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) ProblemDetails (`application/problem+json`). `type` is `urn:eventflow:problems:<slug>`. Validation errors (400) carry `errors: { "<camelCaseField>": ["message"] }` |
| Rate limits | 429 `rate-limited` with `Retry-After` (seconds); see [SECURITY.md §5](SECURITY.md#5-abuse-protection) |

Common status codes: **401** without a valid access token (missing, expired, or revoked through the security
stamp). **403** when signed in without the required permission. **409** for a business-rule conflict.

## Anonymous endpoints (the complete list)

`GET /health`, `/health/live`, `/health/ready` · `GET /api/v1/ping` · Swagger · `POST /api/v1/auth/register`,
`/login`, `/refresh`, `/confirm-email`, `/forgot-password`, `/reset-password`. Everything else requires a signed-in
user. A test enumerates every endpoint and fails if anything else is anonymous.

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

## Administration

All need the stated permission (SystemAdministrator has both by default); otherwise **403**.

### Users: `users.manage`

| Method & path | Body | Success | Errors |
|---|---|---|---|
| `GET /api/v1/users?page=1&pageSize=20&search=` | | **200** `{ items: [UserSummary], page, pageSize, totalCount }`; `search` matches e-mail, first or last name | 400 (`page` ≥ 1, `pageSize` 1–100) |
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
| `PUT /api/v1/roles/{id}/permissions` | `{ permissions: ["events.create", …] }` (replaces the set) | **204**; members' current access tokens stop working within 60 s and their next refresh carries the new set | 400 (unknown code); 404; 409 (SystemAdministrator must keep `users.manage` and `roles.manage`) |
| `GET /api/v1/permissions` | | **200** `[{ code, module, description }]` (41 codes) | |

Roles are the six system roles from [DATABASE_DESIGN.md §7](DATABASE_DESIGN.md). They cannot be created, renamed or
deleted through the API.
