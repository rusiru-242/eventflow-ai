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
- Read CORS origins from `Cors:AllowedOrigins` (JSON array, or a comma-separated env var `Cors__AllowedOrigins`).
- `docker-compose.yml` passes each service only the variables it lists. Never give the AI service the whole `.env`.
- Record architecture decisions in `docs/adr/NNNN-title.md`. Update `docs/PROJECT_PROGRESS.md` at the end of each phase.
