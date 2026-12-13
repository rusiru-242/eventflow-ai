# CLAUDE.md — EventFlow AI

## Project
EventFlow AI is an AI-powered event management platform built as a monorepo. The ASP.NET Core API is the single
gateway to data and business rules. The web app, the mobile app and the internal AI service all go through it.
The database (later phases) is Neon PostgreSQL, managed with EF Core migrations.

## Monorepo map
| Path | What | Stack |
|---|---|---|
| `backend/` | API (modular monolith): `src/EventFlow.{Api,Application,Domain,Infrastructure}`, `tests/EventFlow.{UnitTests,IntegrationTests}` | .NET 10, ASP.NET Core, Serilog, Asp.Versioning, Swashbuckle, xUnit |
| `frontend/` | Web app | React + TS + Vite, Tailwind, shadcn/ui, React Router, TanStack Query, Zustand, RHF + Zod, Recharts |
| `mobile/` | Mobile app | Flutter, Riverpod, Dio, GoRouter |
| `ai-service/` | Internal agent service (no DB access) | Python 3.12, FastAPI, LangGraph, Pydantic v2 |
| `docs/` | Architecture docs, ADRs (`docs/adr`), phase prompts (`docs/phase-prompts`), progress | Markdown |
| `scripts/` | `dev-up.{sh,ps1}`, `check.{sh,ps1}` | bash / PowerShell |
| `.github/workflows/` | One CI workflow per app (path-filtered) | GitHub Actions |

Backend layering: `Api → Application, Infrastructure`; `Infrastructure → Application, Domain`; `Application → Domain`;
`Domain → nothing`. (Unit tests in `ArchitectureTests` check this.)

## Commands
```bash
# Backend (from backend/)
dotnet build -c Release && dotnet test -c Release
dotnet run --project src/EventFlow.Api --launch-profile http     # http://localhost:5000, /swagger

# Frontend (from frontend/)
npm ci && npm run lint && npm test && npm run build
npm run dev                                                       # http://localhost:5173 (needs .env.local)

# Mobile (from mobile/)
flutter pub get && flutter analyze && flutter test
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000       # Android emulator

# AI service (from ai-service/, venv active)
ruff check . && ruff format --check . && mypy app && pytest
uvicorn app.main:app --reload --port 8000

# Everything
./scripts/check.sh            # or .\scripts\check.ps1
docker compose up --build     # api :5000, ai-service :8000
```

## Rules
1. Work phase by phase; never implement future phases.
2. Inspect the repository before changing code; preserve working functionality.
3. Only the ASP.NET Core API accesses the database. React, Flutter and the AI service talk only to the API.
4. Never hardcode or commit secrets; configuration comes from environment variables / user-secrets.
5. Permissions are enforced in the backend; hiding UI is not security.
6. AI agents only propose; execution requires backend validation and human approval.
7. No fake/mock data presented as working functionality in production code.
8. Every phase ends with passing builds/tests and an honest completion report.
9. Ask before major architectural changes.

## Git workflow
- Never commit directly to `main`.
- Each phase starts with `git switch main && git pull && git switch -c phase/NN-short-name`.
- All work for the phase is committed on that branch and pushed.
- The human opens a PR, waits for CI to pass, merges with "Create a merge commit" (never squash), then tags `main`
  with `phase-NN`.

## Conventions and gotchas
- `backend/Directory.Build.props` sets `TreatWarningsAsErrors`, so any new warning breaks the build.
- Pin Microsoft.* / ASP.NET Core NuGet packages to **10.0.x**. The latest NuGet versions target .NET 11.
- FluentAssertions is pinned to **7.x** (Apache-2.0). v8+ has a commercial licence.
- The frontend uses TypeScript **6.0.x** because typescript-eslint doesn't support TS 7 yet.
- Read CORS origins from `Cors:AllowedOrigins`. An appsettings array wins over a comma-separated `Cors__AllowedOrigins`:
  Development lists origins in `appsettings.Development.json`, so override them there with indexed env vars
  (`Cors__AllowedOrigins__0`, `__1`). The comma form only works where no appsettings array is set (Docker/Production).
- `docker-compose.yml` passes each service only the variables it lists. Never give the AI service the whole `.env`.
- API conventions (docs/API_DOCUMENTATION.md "Conventions"): UTC-only times with `Z`/`+00:00`; money as a 2-decimal
  string with a currency; enums as names; paging `page`/`pageSize` (1–100) → `{items, page, pageSize, totalCount,
  totalPages}`; allow-listed `sort=field[:asc|desc]`; domain errors as ProblemDetails `urn:eventflow:problems:<slug>`
  (throw `ProblemException`); ETag from `xmin` + `If-Match` (428/412); `Idempotency-Key` on POSTs that must not run
  twice (`RequireIdempotencyKey<T>()`); records you may not see answer 404, a missing permission 403.
- Event status changes only through `EventStatusChanger` (one transaction: event + history + audit). Explicit
  transactions run inside `db.InTransactionAsync` (the retrying execution strategy needs it). Lock order: event row,
  then ticket-type row.
- Global lock order (`LockOrder`): event row, then venue advisory locks (ascending id), then equipment rows
  (`LockEquipmentAsync`, one ordered `FOR UPDATE`), then the budget row (`BudgetService.LockBudgetAsync`), then
  reservation/allocation/approval-request rows. Skip levels, never go back up.
  Venue scoping goes through `VenueAccess` (403 outside the caller's venues); bulk reservation changes go through
  `ReservationLedger`, bulk allocation changes through `AllocationLedger` (audit + outbox).
- Approval-path status changes (UnderReview, Approved/Rejected/ChangesRequested, Scheduled) go through
  `ApprovalService` and `SchedulingService`, never `/transitions`. The organizer never decides their own request.
- Recurring work is an `IRecurringJob` registered with `AddRecurringJob` (`Jobs:<Name>:*` settings, advisory-lock
  leader election). The integration test host disables every job; tests call `JobRunner.RunOnceAsync`.
- After an API contract change: `UPDATE_OPENAPI=1 dotnet test --filter OpenApiDocumentTests` (backend), then
  `npm run gen:api` (frontend), and commit both `openapi/v1.json` and `src/lib/api/schema.d.ts`; CI checks both.
- Notifications come only from the outbox: write an `outbox_messages` row in the business transaction and add its
  type to `OutboxRouter` (recipients, text, app-relative link). The dispatcher applies preferences, writes
  `notifications`, queues e-mail and pushes over SignalR. Never insert `notifications` rows directly.
- Built portal pages are mapped in `PORTAL_PAGES` (`frontend/src/app/route-modules.ts`); unmapped nav entries render
  the placeholder.
- Add new feature endpoints to `EndpointPermissionTests` (`Catalog` and the route prefixes) so the role sweep covers them.
- The API needs `Qr:SigningKey` (≥ 32 bytes) as well as the Jwt settings: `scripts/dev/set-dev-secrets.ps1` creates both.
- Record architecture decisions in `docs/adr/NNNN-title.md`. Update `docs/PROJECT_PROGRESS.md` at the end of each phase.
