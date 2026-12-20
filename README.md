# EventFlow AI

EventFlow AI is an AI-powered event management platform. This monorepo contains:

| App | Path | Stack |
|---|---|---|
| API (the only component that touches the database) | [`backend/`](backend) | C# / ASP.NET Core on .NET 10 (layered modular monolith) |
| Web app | [`frontend/`](frontend) | React, TypeScript, Vite, Tailwind CSS, shadcn/ui, TanStack Query |
| Mobile app | [`mobile/`](mobile) | Flutter, Riverpod, Dio, GoRouter |
| AI service (internal, no database access) | [`ai-service/`](ai-service) | Python 3.12, FastAPI, LangGraph, Pydantic v2 |

Data lives in Neon PostgreSQL, accessed only by the API through EF Core.
**Current status:** Phase 03 (authentication and role-based access control) is in review. See [docs/PROJECT_PROGRESS.md](docs/PROJECT_PROGRESS.md).

## Prerequisites

| Tool | Version used | Notes |
|---|---|---|
| .NET SDK | 10.0.404 | Pinned in `backend/global.json` (`rollForward: latestFeature`) |
| Node.js / npm | 24.x LTS / 11.x | CI uses the current LTS |
| Flutter / Dart | 3.47.x stable / 3.13.x | |
| Python | 3.12.x | The AI service requires `>=3.12,<3.13` |
| Docker Desktop | 29.x, Compose v5 | Optional; runs the API and AI service in containers |

## Configuration

No secrets are committed. Copy [`.env.example`](.env.example) to `.env` (git-ignored) or use `dotnet user-secrets` for
the API (database connection strings: see [Database](#database)). The web app reads `VITE_API_BASE_URL` from `frontend/.env.local`
(see `frontend/.env.example`).

## Running locally

### API: http://localhost:5000
The API needs JWT settings before it starts. Once per machine, from the repository root:
```powershell
powershell -ExecutionPolicy Bypass -File scripts/dev/set-dev-secrets.ps1
```
It generates a random 64-byte signing key and stores it with `Jwt:Issuer` and `Jwt:Audience` in the API's
user-secrets. The key is never printed. Re-running it changes nothing; `-Rotate` replaces the key. Without these
settings the API stops at startup with a message naming the missing setting.
```bash
cd backend
dotnet run --project src/EventFlow.Api --launch-profile http
```
- `GET /health`: overall health, including the database
- `GET /health/ready`: readiness (database reachable); `GET /health/live`: liveness (no database)
- `GET /api/v1/ping`: `{ "status": "ok", "version": "0.1.0", "timestampUtc": "..." }`
- `/swagger`: Swagger UI (Development, or when `Swagger__Enabled=true`)

Without a database connection string the API still starts: `/health/live` is 200 and `/health/ready` is 503.

Background jobs (expired-hold release, idempotency cleanup) are **off in Development**, so a local API does not
keep the Neon dev database awake. The start-up log says which jobs run (`Recurring jobs enabled: none`). To run one
locally, override its setting for that run, e.g. in PowerShell:
```powershell
$env:Jobs__ReleaseExpiredVenueHolds__Enabled = "true"
dotnet run --project src/EventFlow.Api --launch-profile http
```

Sign-in (web app at http://localhost:5173/login, or [`requests/auth.http`](backend/src/EventFlow.Api/requests/auth.http)):
the seeded demo accounts (`admin@eventflow.test`, `organizer@eventflow.test`, `attendee@eventflow.test`, …) use the
demo password you chose during the database setup. In Development, the confirmation and reset links for new
accounts are written to the API log instead of being e-mailed. Authentication and permissions:
[docs/SECURITY.md](docs/SECURITY.md); endpoints: [docs/API_DOCUMENTATION.md](docs/API_DOCUMENTATION.md).

## Database

PostgreSQL on Neon, managed with EF Core migrations ([design](docs/DATABASE_DESIGN.md)). The API connects as the
low-privilege role `eventflow_app` (`ConnectionStrings:DefaultConnection`, pooled endpoint); migrations and seeding
use the owner role (`ConnectionStrings:MigrationsConnection`, direct endpoint). Both live in user-secrets, never in
the repository. The API never migrates at startup.

- First-time setup and every later migration: **[docs/NEON_SETUP.md](docs/NEON_SETUP.md)** (PowerShell scripts in
  `scripts/db/`, which run `psql` from the `postgres:17` Docker image).
- Seeding: `dotnet run --project src/EventFlow.Api -- seed [--demo]` (demo data only in Development).
- Tests start their own throwaway PostgreSQL container (Testcontainers), so `dotnet test` needs Docker running but
  no connection string.

### Web app: http://localhost:5173
```bash
cd frontend
cp .env.example .env.local     # VITE_API_BASE_URL=http://localhost:5000
npm ci
npm run dev
```

### Mobile app
```bash
cd mobile
flutter pub get
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000   # Android emulator: the host is 10.0.2.2
flutter run --dart-define=API_BASE_URL=http://localhost:5000  # iOS simulator / desktop / web
```

### AI service: http://localhost:8000
```bash
cd ai-service
py -3.12 -m venv .venv                 # macOS/Linux: python3.12 -m venv .venv
.venv\Scripts\activate                 # macOS/Linux: source .venv/bin/activate
pip install -e ".[dev]"
uvicorn app.main:app --reload --port 8000
```

### Whole stack
```bash
docker compose up --build              # API :5000 + AI service :8000 (needs Jwt__SigningKey in .env)
./scripts/dev-up.sh                    # same, via the script (Windows: .\scripts\dev-up.ps1)
./scripts/dev-up.sh --native           # API + AI service + web without Docker (Windows: -Native)
```

`docker compose up` was run end to end in Phase 18 (both images build, both containers become healthy, the API answers
`/health/ready`). What it needs, learned from that run:

- The compose file does not create the schema. Apply it first (`scripts/db/neon-setup.ps1`, or `docs/db/migrations.sql`
  with `psql`). Against an empty database the background jobs log a `42P01` error every interval until you do.
- `AiService__SharedSecret` (API) and `SERVICE_SHARED_SECRET` (AI service) must be the same value, or every AI call is refused.
- `Jwt__SigningKey` and `Qr__SigningKey` (32+ bytes each) and `ConnectionStrings__DefaultConnection` come from your `.env`.
- Outside Development the API starts without an e-mail sender, so `POST /auth/register` answers 503
  `email-not-configured` by design (Phase 19 adds delivery).
- The API container prints `libgssapi_krb5.so.2: cannot open shared object file` once at start. It is Npgsql probing for
  Kerberos; it is harmless because the database uses passwords.

## Running all tests

```bash
./scripts/check.sh                     # Windows: .\scripts\check.ps1
```
Or one app at a time:

| App | Command |
|---|---|
| backend | `dotnet build -c Release && dotnet test -c Release` (Docker must be running) |
| frontend | `npm run lint && npm test && npm run build` |
| mobile | `flutter analyze && flutter test` |
| ai-service | `ruff check . && mypy app && pytest` |

GitHub Actions runs the same checks for each app (`.github/workflows/`), triggered by changes under that app's folder.

## Documentation
- [CLAUDE.md](CLAUDE.md): project rules and commands for AI-assisted development
- Deploying to production: [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md), operations: [docs/RUNBOOK.md](docs/RUNBOOK.md), blueprint: [render.yaml](render.yaml).
- [docs/](docs): architecture, security, API, progress, ADRs and phase prompts
