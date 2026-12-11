# EventFlow AI — Phase 02, Part B: Database Implementation

## Context
Part A produced docs/DATABASE_DESIGN.md (commit 71c3507). The human has reviewed it. Implement it exactly, with the decisions below. This part works ONLY against local Docker PostgreSQL (Testcontainers). Do NOT connect to Neon, and NEVER read, print, or ask for any connection string, password or the user-secrets file. The human applies the schema to Neon afterwards using the runbook you write.

## Inspect first
Read CLAUDE.md, docs/DATABASE_DESIGN.md and docs/PROJECT_PROGRESS.md. Report any conflict before coding.

## Step 1 — Record the review decisions in docs/DATABASE_DESIGN.md
Update §9 with a "Decision" column and apply each decision throughout the doc:
- Q1: Platform default currency LKR (system_settings key currency.default = "LKR"). One currency per event; app-enforced. No FX in v1. Demo seed uses LKR.
- Q2: Accepted (nullable event dates until Approved).
- Q3: Keep users.phone_number only. REMOVE user_profiles.phone.
- Q4: Accepted. The grants script also revokes DELETE on all never-delete tables listed in Q4.
- Q5: Accepted. No indexes on created_by/updated_by (FKs kept).
- Q6: Accepted. UNIQUE (equipment_id, serial_number) instead of global.
- Q7: Accepted (plaintext ticket codes in v1; revisit in Phase 18).
- Q8, Q9, Q10, Q11: Accepted.
- Q12: Accepted. Apply fn_reject_modification (UPDATE/DELETE/TRUNCATE) to approval_decisions, event_status_history, check_ins, resource_movements, ai_tool_calls, ai_validation_results, ai_proposal_items.
- Q13: Accepted. Add CHECK (amount = round(quantity * unit_cost, 2)) on budget_items.
- Q14–Q19: Accepted.
Also apply these review findings:
- R1: Demo seed adds a second approver approver2@eventflow.test, so the 2-approval High-value policy is testable.
- R2: The app runtime connects as eventflow_app over the pooled endpoint; migrations/seed run as the owner over the direct endpoint. Document clearly which connection string uses which role.
- R3: The human has no local psql. Provide scripts/db/*.ps1 wrappers that run psql from the official postgres:17 Docker image (mount scripts/sql read-only), reading connection strings and passwords ONLY from environment variables or Read-Host -AsSecureString prompts — never from arguments echoed to the console, never written to disk.
- R4: audit_logs cannot be truncated, so integration tests must isolate data by creating a fresh database per test collection (template database or per-collection CREATE DATABASE from a migrated template), not by TRUNCATE.

## Step 2 — Implementation
Packages (Infrastructure only, all 10.0.x, compatible with .NET 10): Npgsql.EntityFrameworkCore.PostgreSQL, EFCore.NamingConventions, Microsoft.AspNetCore.Identity.EntityFrameworkCore, Microsoft.EntityFrameworkCore.Design (Api or Infrastructure as needed). Health check package for EF/Npgsql in Api. Add a local dotnet tool manifest with dotnet-ef pinned to 10.0.x.

Domain:
- Entities and enums for all 52 tables as per the design. Base types for profiles S/M/T. Ids generated with Guid.CreateVersion7() (including Identity users/roles — override the default id generation).
- No business logic beyond invariants needed by the schema (the event state machine comes in Phase 05).

Infrastructure:
- EventFlowDbContext : IdentityDbContext<...uuid keys...> with renamed Identity tables, UseSnakeCaseNamingConvention(), one IEntityTypeConfiguration per entity in Persistence/Configurations/<Domain>/.
- Enum → varchar(32) string conversion plus a model-builder helper that generates every enum CHECK from the C# enum (single source of truth). A unit test proves every enum column has a matching CHECK.
- xmin concurrency tokens, soft-delete query filters (events, venues, equipment), all indexes/partial indexes/CHECKs from the design (including HOR range checks).
- SaveChanges interceptors: (a) set created_at/updated_at; (b) set created_by/updated_by from an ICurrentUserAccessor abstraction (returns null for now); (c) reject non-UTC DateTime values. Audit interceptor: create the skeleton that writes audit_logs rows for changed entities, but keep it DISABLED by default (enabled in Phase 03 once a current user exists). Never log secrets/hashes.
- Npgsql data source with EnableRetryOnFailure (Neon scale-to-zero cold starts) and a command timeout. Connection string ConnectionStrings:DefaultConnection.
- Design-time DbContext factory that reads ConnectionStrings:MigrationsConnection from environment variables or the Api project's user-secrets (call dotnet user-secrets init on EventFlow.Api if not done). It must fail with a clear message if missing, without printing anything sensitive.
- Migrations in Infrastructure/Persistence/Migrations:
  1. InitialSchema (EF generated). Review the generated SQL (dotnet ef migrations script) for correctness.
  2. ExtensionsExclusionsTriggers (raw SQL): btree_gist, both exclusion constraints, the GiST allocation index, block/reservation trigger (EF001/EF002), append-only guard (EF003) on audit_logs and the Q12 tables, ai_proposals immutability (EF004). Full Down().
  Commit a generated idempotent SQL script to docs/db/migrations.sql for reference.
- Exception mapping in Api: PostgresException 23P01 → 409 venue-conflict; EF001 → 409 venue-blocked; EF002 → 409 venue-block-conflict; 23505 → 409 duplicate; 23514 → 400/422 validation (choose and document); DbUpdateConcurrencyException → 409 concurrency-conflict; EF003/EF004 → 500 logged. ProblemDetails, no internal details leaked.
- Health check: /health includes a database check (tagged "db"); add /health/ready including db and /health/live without it.
- The API never runs migrations at startup in any environment.

Seeding (application seeder, idempotent upserts by natural key):
- Command: dotnet run --project src/EventFlow.Api -- seed [--demo]  (exits after seeding; does not start the web host).
- Reference seed: everything in DATABASE_DESIGN §7.1 (with Q9 change: EventOrganizer gets venues.read and equipment.read) plus system_settings currency.default = LKR.
- Demo seed: §7.2 with R1, LKR amounts, only when ASPNETCORE_ENVIRONMENT=Development AND --demo; password from configuration key Seed:DemoUserPassword (user-secrets); clear error if missing.
- The seeder uses the connection string given by a --connection-name option (default MigrationsConnection, because seeding needs owner rights only if new tables appear; otherwise DefaultConnection also works). Document which to use.

SQL scripts (scripts/sql):
- create-app-role.sql (per design §6.1; password via psql variable).
- grant-app-privileges.sql (per §6.2 + Q4 DELETE revocations). Keep the body plain SQL (psql meta-commands only in the header lines) so integration tests can execute it.
PowerShell wrappers (scripts/db), all using docker run --rm postgres:17 psql:
- db-migrate.ps1: runs dotnet ef database update using MigrationsConnection from user-secrets/env (no psql needed).
- db-create-app-role.ps1: prompts for the eventflow_app password with Read-Host -AsSecureString (with a helper to generate a strong random one and show it ONCE so the human can store it), then runs create-app-role.sql.
- db-grant.ps1: runs grant-app-privileges.sql.
- db-seed.ps1: runs the seed command (optional -Demo).
Each wrapper reads the owner connection URL from an environment variable EVENTFLOW_MIGRATIONS_URL (postgresql:// form) when psql needs it, and explains how to set it for the current session only.

## Step 3 — Tests (Testcontainers, postgres:17 image)
Integration tests in EventFlow.IntegrationTests (shared container fixture, fresh database per collection per R4). Required tests:
1. All migrations apply to an empty database; a second update is a no-op; Down() of migration 2 runs and re-Up succeeds.
2. pg_extension/pg_constraint/pg_trigger contain every object from migration 2.
3. Venue reservations: overlapping Held/Confirmed for same venue → 23P01; back-to-back [10,12)+[12,14) allowed; overlap with a Released row allowed.
4. Concurrency: 2 (and 20) parallel transactions inserting the same venue slot → exactly 1 succeeds, rest 23P01. Run in a loop of 25 iterations.
5. Block vs reservation: EF001 and EF002 raised in both directions, including a concurrent attempt (one block + one reservation in parallel) → exactly one succeeds.
6. audit_logs and every Q12 table: UPDATE/DELETE/TRUNCATE → EF003.
7. ai_proposals: payload change → EF004; status change allowed; delete → EF004.
8. CHECKs: negative money, sold > capacity, ends_at <= starts_at, bad currency format, bad enum value, budget amount mismatch, approval reject without comment — each rejected.
9. Unique/partial uniques: duplicate active registration rejected; re-register after cancel allowed; duplicate check-in rejected; one pending approval per event; one active AI workflow per event; serial number unique per equipment item only.
10. Grants: create eventflow_app in the container, run grant-app-privileges.sql, connect as eventflow_app: SELECT/INSERT work; UPDATE/DELETE on audit_logs fail (privilege error); DELETE on a Q4 table fails; CREATE TABLE fails.
11. Seeding: reference seed twice → identical row counts; demo seed twice → identical counts; demo seed refuses outside Development.
12. xmin: two contexts updating the same event → second gets DbUpdateConcurrencyException.
13. Soft delete: a deleted venue disappears from queries, and its slug can be reused.
Unit tests: enum CHECK generation coverage; UTC enforcement interceptor; permission seed matches the matrix table (41 codes + Q9 change); every entity has a configuration.
CI: backend.yml must run the Testcontainers tests on ubuntu-latest (Docker is available there). No database secrets in CI.

## Step 4 — Documentation
- docs/DATABASE_DESIGN.md: decisions recorded, status "Implemented in Phase 02".
- docs/NEON_SETUP.md: a step-by-step runbook for the human (Windows PowerShell), with NO real values: set user-secrets for MigrationsConnection (owner, direct); run db-migrate.ps1; run db-create-app-role.ps1; run db-grant.ps1; build DefaultConnection for eventflow_app on the pooled host (show the Npgsql format with placeholders); set it with dotnet user-secrets; set Seed:DemoUserPassword; run db-seed.ps1 -Demo; start the API and check /health/ready. Include how to verify in the Neon console (Tables view) and how to repeat everything on the production branch later.
- README.md: database section pointing to NEON_SETUP.md.
- docs/PROJECT_PROGRESS.md: Phase 02 → "In review" with a note "Awaiting Neon apply by human".
- Save this prompt as docs/phase-prompts/phase-02b-prompt.md.

## Acceptance criteria
- dotnet build -c Release: 0 warnings, 0 errors. All unit and integration tests pass locally (Docker) — report counts.
- scripts/check.ps1 passes for all four apps.
- No connection string, password or secret in any tracked file (run the secret scan and git check-ignore checks again).
- The API starts with no database configured and /health/live is 200 while /health/ready reports the db unhealthy (no crash, no secret in the error).
- Generated migration SQL reviewed; nothing in it is environment-specific.

## Git
Commit in logical steps (suggested):
1. docs(db): record review decisions
2. feat(db): add domain entities, DbContext and configurations
3. feat(db): add initial and raw-SQL migrations
4. feat(db): add seeders and database scripts
5. test(db): add constraint, concurrency and grants integration tests
6. docs(db): add Neon setup runbook
Do not push.

## Completion report format
1. Summary
2. Packages and versions added
3. Files created/changed (grouped)
4. Every command run with result; test counts per suite
5. Acceptance criteria checklist with evidence
6. Not completed / not verified (Neon apply is expected to be pending)
7. Deviations from the design or this prompt, with reasons
8. Risks and recommendations for Phase 03
