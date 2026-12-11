# EventFlow AI — Phase 01: Project Initialization & Repository Setup

## Project context
You are implementing EventFlow AI, an AI-powered event management platform. It is a monorepo with four apps:
- backend/  : C# ASP.NET Core Web API on .NET 10 (modular monolith; layered projects Api, Application, Domain, Infrastructure). This is the ONLY component that will ever access the database or hold business rules.
- frontend/ : React + TypeScript + Vite + Tailwind CSS + shadcn/ui + React Router + TanStack Query + Zustand + React Hook Form + Zod + Recharts + Lucide React.
- mobile/   : Flutter + Dart + Riverpod + Dio + GoRouter.
- ai-service/: Python 3.12 + FastAPI + LangGraph + Pydantic v2 (internal service; it will never get database credentials).
The database (later phases) is Neon PostgreSQL via EF Core migrations. This phase creates NO database schema and needs NO Neon connection.

## Phase objective
Create a clean, buildable monorepo where all four apps build, start, and pass a smoke test locally and in GitHub Actions CI. Do not implement any business features.

## Before you change anything
1. Inspect the current folder (it should be empty apart from .git). Report anything unexpected before proceeding.
2. Check installed tool versions (dotnet, node, npm, python, flutter, docker) and report them. If a required tool is missing, stop and tell me.

## Tasks

### 1. Root structure
Create:
eventflow-ai/
├── backend/
│   ├── EventFlow.sln
│   ├── global.json                 (pin the installed .NET 10 SDK, rollForward latestFeature)
│   ├── Directory.Build.props        (Nullable enable, ImplicitUsings enable, TreatWarningsAsErrors true, LangVersion latest)
│   ├── src/EventFlow.Api/
│   ├── src/EventFlow.Application/
│   ├── src/EventFlow.Domain/
│   ├── src/EventFlow.Infrastructure/
│   └── tests/EventFlow.UnitTests/ , tests/EventFlow.IntegrationTests/
├── frontend/
├── mobile/
├── ai-service/
├── docs/ (PROJECT_BLUEPRINT.md, SYSTEM_ARCHITECTURE.md, DATABASE_DESIGN.md, API_DOCUMENTATION.md, AI_AGENT_ARCHITECTURE.md, SECURITY.md, PROJECT_PROGRESS.md, adr/, phase-prompts/)
├── scripts/
├── .github/workflows/
├── docker-compose.yml
├── .editorconfig
├── .env.example
├── .gitignore
├── README.md
└── CLAUDE.md

### 2. Backend
- Project references: Api → Application, Infrastructure; Infrastructure → Application, Domain; Application → Domain. Domain references nothing.
- Api: Program.cs with Serilog (console, structured JSON in non-Development), Swagger/OpenAPI, Asp.Versioning (URL segment, /api/v1), ProblemDetails + a global exception handler, CORS whose allowed origins come from configuration (Cors:AllowedOrigins), the built-in rate limiter registered (a permissive global policy for now), and health checks.
- Endpoints: GET /health (no auth) and GET /api/v1/ping returning { "status": "ok", "version": "<assembly version>", "timestampUtc": ... }.
- appsettings.json contains NO secrets. Add appsettings.Development.json with only non-secret values.
- Add empty `DependencyInjection.cs` extension classes in Application and Infrastructure (AddApplication, AddInfrastructure).
- UnitTests: xUnit + FluentAssertions, one trivial test.
- IntegrationTests: xUnit + WebApplicationFactory, one test calling /health and /api/v1/ping (no database yet).

### 3. Frontend
- Vite React TypeScript (strict mode), path alias `@/` → src.
- Tailwind CSS configured, shadcn/ui initialized (add just Button for now).
- Install the full stack listed in the context (react-router-dom, @tanstack/react-query, zustand, react-hook-form, zod, @hookform/resolvers, recharts, lucide-react).
- Folder skeleton: src/app, src/components/ui, src/components, src/features, src/lib, src/stores.
- One placeholder route "/" that renders "EventFlow AI" and calls GET /api/v1/ping through a small fetch client using `import.meta.env.VITE_API_BASE_URL`, showing the result or an error state.
- Vitest + React Testing Library + jsdom: one smoke test. ESLint + Prettier configured; scripts: dev, build, lint, test.
- frontend/.env.example with VITE_API_BASE_URL=http://localhost:5000 (no secrets).

### 4. Mobile
- `flutter create` with org `com.eventflow`, project name `eventflow_mobile`, inside mobile/.
- Add flutter_riverpod, go_router, dio, flutter_secure_storage.
- lib/ skeleton: core/ (env, router, theme, network), features/, shared/.
- API base URL via `--dart-define=API_BASE_URL=...` (document that Android emulator must use http://10.0.2.2:<port>).
- One placeholder screen that calls /api/v1/ping with Dio and shows loading / success / error states.
- One widget test. `flutter analyze` must pass with zero issues.

### 5. AI service
- pyproject.toml (Python 3.12), dependencies: fastapi, uvicorn, pydantic>=2, pydantic-settings, httpx, langgraph. Dev: pytest, ruff, mypy.
- app/main.py with GET /health returning {"status":"ok"}.
- Skeleton packages (empty __init__.py with a one-line docstring): app/graph, app/tools, app/schemas, app/llm, app/security.
- Settings via pydantic-settings reading env vars (BACKEND_BASE_URL, SERVICE_SHARED_SECRET, LLM_PROVIDER, LLM_API_KEY, LLM_MODEL) — all optional for now, never logged.
- One pytest test for /health. ruff and mypy pass.
- Dockerfile for the AI service.

### 6. Docker & scripts
- Dockerfile for the API (multi-stage).
- docker-compose.yml running api and ai-service locally (no database yet; leave a commented-out section describing Neon usage in later phases).
- scripts/: dev-up.sh (and .ps1 for Windows) that start the stack; a check.sh/.ps1 that runs all builds and tests.

### 7. CI (GitHub Actions)
Four workflows, each triggered on push and pull_request for its own path:
- backend.yml: setup .NET from global.json, restore, build (Release), test.
- frontend.yml: Node LTS, npm ci, lint, test, build.
- mobile.yml: Flutter stable, pub get, analyze, test.
- ai-service.yml: Python 3.12, install, ruff, mypy, pytest.
Use dependency caching. No secrets are needed in this phase.

### 8. Repository hygiene
- .gitignore covering .NET (bin/obj), Node (node_modules, dist), Flutter/Dart (.dart_tool, build), Python (.venv, __pycache__), IDE folders, and ALL env/secret files: .env, .env.*, !.env.example, appsettings.*.local.json, google-services.json, GoogleService-Info.plist, *.pfx, *.key.
- Root .env.example listing variable NAMES only (empty values): ConnectionStrings__DefaultConnection, ConnectionStrings__MigrationsConnection, Jwt__SigningKey, Jwt__Issuer, Jwt__Audience, AiService__BaseUrl, AiService__SharedSecret, Qr__SigningKey, Cors__AllowedOrigins, BACKEND_BASE_URL, SERVICE_SHARED_SECRET, LLM_PROVIDER, LLM_API_KEY, LLM_MODEL.
- .editorconfig for C#, TS, Dart, Python.

### 9. CLAUDE.md (project rules for future phases)
Write a concise CLAUDE.md containing: project summary; the monorepo map; commands to build/test each app; and these rules:
1. Work phase by phase; never implement future phases.
2. Inspect the repository before changing code; preserve working functionality.
3. Only the ASP.NET Core API accesses the database. React, Flutter and the AI service talk only to the API.
4. Never hardcode or commit secrets; configuration comes from environment variables / user-secrets.
5. Permissions are enforced in the backend; hiding UI is not security.
6. AI agents only propose; execution requires backend validation and human approval.
7. No fake/mock data presented as working functionality in production code.
8. Every phase ends with passing builds/tests and an honest completion report.
9. Ask before major architectural changes.

### 10. Documentation
- README.md: what the project is, prerequisites with versions, how to run each app locally, how to run all tests.
- docs/*.md: create each file with a title and a short "To be completed in Phase NN" note, except PROJECT_PROGRESS.md which must contain a table of all 20 phases with status (Phase 01 = In review, rest = Not started).
- docs/adr/0001-monorepo-and-layered-backend.md recording the structure decision.
- Save this prompt as docs/phase-prompts/phase-01-prompt.md.

## Database requirements
None in this phase. Do not add EF Core packages, migrations or connection strings yet.

## API requirements
Only GET /health and GET /api/v1/ping, both documented in Swagger.

## UI requirements
Placeholder screens only (web and mobile), each with loading, success and error states.

## Security requirements
No secrets anywhere in the repo. CORS origins from config. Verify with `git grep -nE "(password|secret|apikey|api_key)\s*[:=]\s*\S+"` that nothing sensitive is committed.

## Testing requirements
All of these must pass locally:
- backend: dotnet build -c Release && dotnet test
- frontend: npm run lint && npm test && npm run build
- mobile: flutter analyze && flutter test
- ai-service: ruff check . && mypy app && pytest

## Acceptance criteria
- All commands above succeed with zero errors.
- The API runs and /health, /api/v1/ping and /swagger respond.
- The web placeholder shows the ping result when the API is running, and an error state when it is not.
- The AI service /health responds.
- docker compose up starts api and ai-service.
- No secrets are committed; .env files are ignored.
- CLAUDE.md, README.md and docs files exist as specified.

## Git
Make one commit at the end (do not push):
chore(repo): initialize monorepo, tooling and CI skeleton

## Completion report format
Reply with:
1. Summary of what was built
2. Tool versions detected
3. Files and folders created (tree, top 3 levels)
4. Every command run and its result (pass/fail, with error output for any failure)
5. Acceptance criteria checklist (✅ / ❌ for each, with evidence)
6. Anything not completed or not verified, and why
7. Deviations from this prompt and the reason
8. Recommendations or risks for Phase 02
