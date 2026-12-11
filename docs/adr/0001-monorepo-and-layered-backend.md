# ADR 0001: Monorepo with a layered ASP.NET Core modular monolith

- **Status:** Accepted
- **Date:** 2026-12-11
- **Phase:** 01

## Context
EventFlow AI has four deliverables: an API, a web app, a mobile app and an AI agent service. They share one product
roadmap, change together phase by phase, and must follow common security rules (a single data gateway, no secrets
in the repo).

## Decision
1. **One Git repository** with top-level folders `backend/`, `frontend/`, `mobile/` and `ai-service/`, plus `docs/`,
   `scripts/` and `.github/workflows/`. Each app keeps its own toolchain and has its own path-filtered CI workflow.
2. **The backend is a modular monolith** split into layered projects:
   - `EventFlow.Domain`: entities and business rules. It references nothing.
   - `EventFlow.Application`: use cases and ports. It references Domain.
   - `EventFlow.Infrastructure`: persistence and external integrations. It references Application and Domain.
   - `EventFlow.Api`: HTTP host and composition root. It references Application and Infrastructure.
   Tests: `EventFlow.UnitTests` (including architecture tests that check the dependency rules) and
   `EventFlow.IntegrationTests` (`WebApplicationFactory`).
3. **The API is the only component with database access.** The web app, the mobile app and the AI service call the
   API. The AI service never receives database credentials, and its agents only propose actions. The API validates
   them, and a human approves them.

## Consequences
- One clone, one set of docs, and atomic cross-app changes. CI stays fast because each workflow runs only when its
  own paths change.
- The layer boundaries are enforced by project references (compile time) and by unit tests.
- Modules can be split out of the monolith later if scale requires it, without changing the client contracts.
- Contributors need all four toolchains to run `scripts/check`. They can still work on a single app on its own.
