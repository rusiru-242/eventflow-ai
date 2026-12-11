# EventFlow AI — Phase 03: Authentication & Role-Based Access Control

## Git (do this first)
git switch main && git pull && git switch -c phase/03-auth
All commits go to phase/03-auth. Follow the Git workflow section in CLAUDE.md. Never commit to main.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/DATABASE_DESIGN.md (§7 permissions and role mapping, §5.6 refresh-token rotation), docs/SECURITY.md and the Phase 02 follow-ups. The schema already contains users, roles, user_roles, permissions, role_permissions, refresh_tokens and user_profiles (Identity schema Version2, uuid keys). Do NOT change the existing schema unless strictly necessary; if you must, add a new migration and say why.
Never connect to Neon, never read or print secrets. All tests use Testcontainers (non-superuser owner role, as in Phase 02).

## Phase objective
Secure authentication for web and mobile clients, and permission-based authorization enforced on every endpoint.

## Requirements

### Identity
- Register Identity with AddIdentityCore (keep the Version2 schema, uuid keys, Guid.CreateVersion7 ids), the EF stores, the default token providers and SignInManager for password checks.
- Password policy: minimum 10 characters, at least 3 of 4 character classes. Unique email required.
- Lockout: enabled for all users, 5 failed attempts → 15 minutes.
- Email confirmation is required before login. Add IEmailSender with a Development implementation that LOGS the confirmation/reset link (never the password) and a "NotConfigured" implementation for other environments that fails clearly. A real provider comes in Phase 19.
- Self-registration always creates an Attendee (never another role) and a user_profiles row (first_name, last_name, time_zone).

### Tokens
- Access token: JWT, HS256, 15 minutes, issuer/audience/signing key from configuration (Jwt:Issuer, Jwt:Audience, Jwt:SigningKey ≥ 32 bytes). Fail fast at startup with a clear message if the key is missing or short (without printing it).
- Claims: sub (user id), email, name, roles, a "perm" claim per permission code, security stamp hash, jti. Keep the token small.
- Refresh token: 256-bit random, opaque, stored only as a SHA-256 hash (refresh_tokens table), 14-day lifetime, rotation on every use, family_id per login. Reuse of a revoked token revokes the whole family and returns 401 (design §5.6, conditional UPDATE).
- Delivery:
  - Web: refresh token in an HttpOnly, Secure (except Development over http), SameSite=Strict cookie scoped to path /api/v1/auth; the access token is returned in the JSON body only.
  - Mobile: client sends header `X-Client: mobile`; the refresh token is returned in the JSON body and sent back in the body.
- Changing a user's roles or password, or locking them out, updates the security stamp and revokes all their refresh tokens. Access tokens carrying an outdated security stamp are rejected (validate the stamp hash against a short-lived cache, max 60 s staleness).

### Authorization
- A permission-based policy provider: endpoints use `.RequireAuthorization("events.create")` (or [Authorize(Policy = "...")]). Policies are created dynamically from the permission code; the check reads the "perm" claims.
- Permission codes are C# constants matching the 41 seeded codes; a unit test asserts they match the seeder exactly.
- Ownership ("_own" permissions) is NOT checked here; provide an IResourceAuthorizer abstraction with a simple implementation and tests, to be used from Phase 05.
- Fallback policy: every endpoint requires an authenticated user unless explicitly marked AllowAnonymous. A reflection/endpoint-data-source test fails if any endpoint is anonymous without being on an explicit allow-list (health, ping, swagger, auth/register, auth/login, auth/refresh, auth/confirm-email, auth/forgot-password, auth/reset-password).

### Current user and audit
- Replace NullCurrentUserAccessor with an HttpContext-based implementation (user id from sub; null for anonymous/system).
- Enable the audit interceptor from Phase 02 and add explicit audit events: user.registered, auth.login_succeeded, auth.login_failed (no password, include reason category), auth.locked_out, auth.refresh_reuse_detected, auth.logout, auth.logout_all, user.roles_changed, user.locked, user.unlocked, role.permissions_changed. Never log tokens, hashes or passwords.

### Endpoints (all under /api/v1, documented in Swagger with the bearer scheme)
Auth:
- POST /auth/register
- POST /auth/login → access token (+ refresh per client type)
- POST /auth/refresh
- POST /auth/logout (current family)
- POST /auth/logout-all (all of the user's tokens)
- POST /auth/confirm-email
- POST /auth/forgot-password (always 202, no user enumeration)
- POST /auth/reset-password
- GET /me → id, email, names, roles, permissions
- PUT /me/profile, POST /me/change-password
Admin (permission users.manage / roles.manage):
- GET /users (paging, search), GET /users/{id}, PUT /users/{id}/roles, POST /users/{id}/lock, POST /users/{id}/unlock
- GET /roles, GET /roles/{id}/permissions, PUT /roles/{id}/permissions, GET /permissions
Rules:
- System roles (is_system) cannot be renamed or deleted (no delete endpoint in this phase).
- An admin cannot remove their own SystemAdministrator role, lock themselves out, or leave the system with zero active administrators (409).
- Validation with FluentValidation; errors as ProblemDetails (consistent with the existing mapping).

### Rate limiting and proxies
- Auth endpoints: per-IP fixed window (login 10/min, register 5/min, forgot-password 3/min, refresh 30/min) → 429 ProblemDetails with Retry-After.
- Add ForwardedHeaders support configured from settings (KnownProxies/KnownNetworks empty by default, documented), so rate limiting works behind a proxy later (Phase 19).

### CORS
- Allow credentials for the configured web origins only (required for the refresh cookie). Never use AllowAnyOrigin with credentials.

### Frontend (minimal, real API)
- Login, Register, Confirm-email-sent, Forgot-password and Reset-password pages (basic Tailwind/shadcn styling; the full design system comes in Phase 04).
- API client: attaches the access token from memory (Zustand, NOT localStorage), sends credentials for /auth calls, on 401 performs ONE single-flight refresh and retries; on refresh failure clears the session and redirects to login.
- On app load, try a silent refresh to restore the session.
- A simple protected page "/me" showing the user's roles and permissions from GET /me.
- Tests with Vitest + MSW: login success/failure, refresh single-flight with two parallel 401s, logout.

### Developer secrets (human runs this, not you)
- Add scripts/dev/set-dev-secrets.ps1 (Windows PowerShell 5.1 and 7): generates a random 64-byte base64 Jwt:SigningKey and stores it in EventFlow.Api user-secrets via stdin JSON without printing it; also sets Jwt:Issuer and Jwt:Audience to sensible dev values if missing. Idempotent: does not overwrite an existing key unless -Rotate is passed.
- Tests generate their own throwaway key in memory.

## Tests (Testcontainers)
Integration:
1. Register → email confirmation required → confirm → login → GET /me returns Attendee + its permissions.
2. Wrong password increments failures; 5 failures → locked out; login during lockout fails with a generic message.
3. Refresh rotation: old token rejected after use; reusing a rotated token revokes the whole family (subsequent refresh with the newest token also fails); audit row written.
4. Logout and logout-all revoke the right tokens.
5. Web flow: refresh cookie has HttpOnly, SameSite=Strict, correct path; mobile flow: token in body.
6. Role change → security stamp changes → existing access token rejected within the staleness window (make the window configurable for the test); refresh tokens revoked.
7. Permission matrix: for each of the 6 seeded roles, call a representative endpoint per permission group and assert 200/403 per docs/DATABASE_DESIGN.md §7 (generated, table-driven).
8. Anonymous-endpoint allow-list test.
9. Admin safety rules: cannot remove own admin role, cannot lock self, cannot remove the last admin.
10. Rate limiting returns 429 with Retry-After.
11. forgot-password returns 202 for unknown emails (no enumeration).
12. No token, password or hash appears in audit_logs.changes or logs (capture logs in the test).
Unit: token service (claims, lifetimes), refresh-token hashing, permission constants vs seeder, password policy, validators.

## Documentation
- docs/SECURITY.md: authentication section (token lifetimes, storage per client, rotation and reuse detection, lockout, rate limits, security stamp, CORS, what is logged/audited, threat notes).
- docs/API_DOCUMENTATION.md: auth and admin endpoints.
- docs/NEON_SETUP.md or README: how the human runs scripts/dev/set-dev-secrets.ps1 before starting the API.
- An HTTP request collection (backend/EventFlow.Api/requests/auth.http) using demo accounts (no real passwords; use a {{demoPassword}} variable).
- docs/PROJECT_PROGRESS.md: Phase 03 → "In review".
- Save this prompt as docs/phase-prompts/phase-03-prompt.md.

## Acceptance criteria
- dotnet build -c Release 0 warnings; all unit and integration tests pass (report counts); scripts/check.ps1 passes for all four apps.
- The permission matrix in DATABASE_DESIGN §7 is enforced by tests.
- No endpoint is anonymous unless on the allow-list.
- No secrets in tracked files (scan + check-ignore).
- Login works end to end in the web app against a locally running API (demo accounts), verified by an automated or headless check.

## Git
Commit in logical steps on phase/03-auth (Conventional Commits), e.g.:
feat(auth): add identity, token and refresh rotation services
feat(auth): add permission-based authorization and current user
feat(auth): add auth and admin endpoints with rate limiting
feat(web): add login flow and authenticated api client
test(auth): add auth, rotation and permission matrix tests
docs(auth): document authentication and authorization
Push the branch: git push -u origin phase/03-auth

## Completion report
1. Summary
2. Packages added (versions)
3. Files created/changed (grouped)
4. Commands run with results; test counts per suite
5. Acceptance checklist with evidence
6. What the human must do (e.g. run set-dev-secrets.ps1) — exact commands
7. Not completed / not verified
8. Deviations with reasons
9. Risks and recommendations for Phase 04
