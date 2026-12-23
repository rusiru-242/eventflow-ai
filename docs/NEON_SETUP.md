# Neon setup runbook (Windows PowerShell)

How to apply the EventFlow AI database (Phase 02) to a Neon branch and connect the API to it.
Every value below is a **placeholder** in `<angle brackets>`. Never paste real hosts, passwords or connection
strings into files in this repository, into issues or into chat. Secrets go into
[user-secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (stored outside the repository, in
`%APPDATA%\Microsoft\UserSecrets\`) or into environment variables of the current PowerShell session.

Background: [DATABASE_DESIGN.md](DATABASE_DESIGN.md) §6 (roles and grants) and §8 (migrations).

## Quick start (recommended)

One wizard runs every step below for you. You only paste secrets when it asks.

1. Have Docker Desktop running and the .NET 10 SDK installed.
2. In the Neon console, open **Connect** for the **dev** branch and choose the database **`eventflow`**.
   Keep the dialog open: you need two URLs from it, the one with **Connection pooling OFF** (the *direct* URL,
   host without `-pooler`) and the one with **Connection pooling ON** (the *pooled* URL, host with `-pooler`).
3. Open a **normal PowerShell window** (not Claude Code or any other tool that records its output), go to the
   repository root and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts/db/neon-setup.ps1
   ```

4. Paste the two URLs when asked (input is hidden), confirm the host names, and choose a demo user password
   (12+ characters).

What the wizard does, in 9 steps: checks your tools and builds the API; asks for the URLs and validates them; stores
`MigrationsConnection`; applies the migrations; creates `eventflow_app` with a random 40-character password;
grants privileges; stores `DefaultConnection`; stores the demo password and seeds reference and demo data; then
verifies the schema, the app role, the seed data and the API's `/health/ready`. It ends with
`Phase 02 Neon setup complete for <host>`.

- **Safe to re-run.** Steps that are already done are detected and repeated safely. Each run generates a **new**
  `eventflow_app` password and stores the matching `DefaultConnection`, so nothing else needs to change.
- If a step fails, the wizard stops, says which step failed and why (with passwords masked), and prints the
  command to resume.
- `-VerifyOnly` runs only the checks, with the connection strings already in user-secrets.
  `-SkipDemo` seeds reference data only.
- The connection strings use `SSL Mode=VerifyFull`. If that fails with a certificate error on your machine, re-run
  with `-SslMode Require` (still encrypted, but the certificate is not checked).
- Secrets are never shown, never passed as command-line arguments and never written to the repository or to temp
  files. They are stored only in the EventFlow.Api user-secrets.

The manual steps below do the same thing by hand.

# Advanced: manual setup

## Roles and connection strings

| Setting | Role | Neon endpoint | Used by |
|---|---|---|---|
| `ConnectionStrings:MigrationsConnection` (user-secrets) | `neondb_owner` (owner) | **direct**: `<endpoint-id>.<region>.aws.neon.tech` | `db-migrate.ps1` (EF migrations), `db-seed.ps1` (default) |
| `EVENTFLOW_MIGRATIONS_URL` (session env var, `postgresql://` form) | `neondb_owner` (owner) | **direct** | `db-create-app-role.ps1`, `db-grant.ps1` (psql in Docker) |
| `ConnectionStrings:DefaultConnection` (user-secrets) | `eventflow_app` (runtime, data only) | **pooled**: `<endpoint-id>-pooler.<region>.aws.neon.tech` | The API at runtime |

- Migrations need the **direct** endpoint: EF Core holds a session-level migration lock, which PgBouncer's
  transaction pooling does not support.
- The API uses the **pooled** endpoint and the low-privilege `eventflow_app` role. It can read and write data but
  cannot change the schema, cannot delete from audit/financial/approval/AI tables, and cannot modify `audit_logs`.
- The web app, the mobile app and the AI service never receive any database credentials.
- The API **never** applies migrations at startup. You run them explicitly (steps 2 and 5).

## Prerequisites

- .NET 10 SDK and Docker Desktop (running). No local `psql` is needed: the scripts run `psql` from the official
  `postgres:17` image.
- A Neon project with a **development branch** (for example `dev`) and its database (`<database>`, usually `neondb`).
- In the Neon console, open **Connect** for the branch. Toggle **Connection pooling** off to see the direct host
  and on to see the pooled host. Note both host names and the `neondb_owner` password; do not save them anywhere
  in the repository.
- A PowerShell window in the repository root. Use a fresh window for this runbook and close it when you are done.

## Step 1: owner connection string in user-secrets

The password is read with hidden input and only ever held in a variable, so it is never shown on screen and never
saved in your PowerShell history (the history records `$owner`, not its value).

```powershell
$pw = Read-Host 'neondb_owner password' -AsSecureString
$owner = "Host=<direct-host>;Database=<database>;Username=neondb_owner;Password=$([Net.NetworkCredential]::new('', $pw).Password);SSL Mode=VerifyFull;Channel Binding=Require"
dotnet user-secrets set 'ConnectionStrings:MigrationsConnection' $owner --project backend/src/EventFlow.Api | Out-Null
Remove-Variable pw, owner
```

`<direct-host>` has **no** `-pooler` in its name. To check that the key exists without printing its value:
`dotnet user-secrets list --project backend/src/EventFlow.Api | ForEach-Object { ($_ -split ' = ')[0] }`.

## Step 2: apply the migrations

```powershell
.\scripts\db\db-migrate.ps1 -List      # optional: shows the 2 migrations and whether they are applied
.\scripts\db\db-migrate.ps1            # applies InitialSchema and ExtensionsExclusionsTriggers
```

To review the SQL first, read [docs/db/migrations.sql](db/migrations.sql) (the idempotent script, kept in sync by a test).

## Step 3: owner URL for psql (this session only)

Copy the **direct** (non-pooled) `postgresql://` URL from the Neon **Connect** dialog. It ends with
`?sslmode=require&channel_binding=require`.

```powershell
$s = Read-Host 'Owner URL (postgresql://neondb_owner:...@<direct-host>/<database>?sslmode=require...)' -AsSecureString
$env:EVENTFLOW_MIGRATIONS_URL = [Net.NetworkCredential]::new('', $s).Password
Remove-Variable s
```

The variable only lives in this PowerShell process. The scripts pass it to Docker as `-e EVENTFLOW_MIGRATIONS_URL`,
so the value never appears on a command line.

## Step 4: create the runtime role `eventflow_app`

```powershell
.\scripts\db\db-create-app-role.ps1 -GeneratePassword   # generates a 40-character password and shows it ONCE
# or
.\scripts\db\db-create-app-role.ps1                     # asks for a password twice (hidden input, 16+ characters)
```

Store the password in your password manager immediately. The role is created with `CREATE ROLE` in SQL (not in the
Neon console, whose roles join `neon_superuser`). Running the script again rotates the password.

## Step 5: grant privileges (after every migration)

```powershell
.\scripts\db\db-grant.ps1
```

Run this after **every** `db-migrate.ps1`. New tables stay inaccessible to `eventflow_app` until you do, so a
forgotten grant fails loudly (`permission denied`) instead of silently granting too much.

## Step 6: runtime connection string (`eventflow_app`, pooled host)

The Npgsql format, with placeholders:

```text
Host=<pooled-host>;Database=<database>;Username=eventflow_app;Password=<eventflow_app-password>;SSL Mode=VerifyFull;Channel Binding=Require
```

`<pooled-host>` **has** `-pooler` in its name. Store it in user-secrets:

```powershell
$pw = Read-Host 'eventflow_app password' -AsSecureString
$app = "Host=<pooled-host>;Database=<database>;Username=eventflow_app;Password=$([Net.NetworkCredential]::new('', $pw).Password);SSL Mode=VerifyFull;Channel Binding=Require"
dotnet user-secrets set 'ConnectionStrings:DefaultConnection' $app --project backend/src/EventFlow.Api | Out-Null
Remove-Variable pw, app
```

## Step 7: demo user password

All demo users (`*@eventflow.test`) share one password from configuration. It must be at least 12 characters long.

```powershell
$pw = Read-Host 'Password for the demo users' -AsSecureString
$demo = [Net.NetworkCredential]::new('', $pw).Password
dotnet user-secrets set 'Seed:DemoUserPassword' $demo --project backend/src/EventFlow.Api | Out-Null
Remove-Variable pw, demo
```

## Step 8: seed

Reference data (roles, 41 permissions, the role matrix, categories, features, budget rules, approval policies,
`currency.default` = LKR) is needed in every environment. Demo data is for the development branch only.

```powershell
.\scripts\db\db-seed.ps1                          # reference data only (environment: Production)

$env:ASPNETCORE_ENVIRONMENT = 'Development'       # demo data is refused in any other environment
.\scripts\db\db-seed.ps1 -Demo                    # reference + demo data (all amounts in LKR)
Remove-Item Env:ASPNETCORE_ENVIRONMENT
```

- Both commands are idempotent: a second run reports `0 reference rows and 0 demo rows added`.
- The seeder uses `MigrationsConnection` (owner) by default. `-ConnectionName DefaultConnection` also works,
  because seeding only inserts data, but the owner connection is recommended.
- Equivalent without the wrapper: `cd backend; dotnet run --project src/EventFlow.Api -- seed [--demo] [--connection-name <name>]`.

## Step 9: start the API and check readiness

From Phase 03 on, the API also needs JWT settings. Once per machine, from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/dev/set-dev-secrets.ps1
```

It generates a random 64-byte `Jwt:SigningKey` (never printed) and sets `Jwt:Issuer` / `Jwt:Audience` in the same
EventFlow.Api user-secrets. Running it again keeps the existing key; `-Rotate` replaces it (signed-in users get a
new access token automatically). The wizard's readiness check starts the API with temporary JWT values of its own,
so it works with or without these settings; `dotnet run` needs them.

```powershell
cd backend
dotnet run --project src/EventFlow.Api --launch-profile http
```

In a second window:

```powershell
Invoke-RestMethod http://localhost:5000/health/ready   # status: Healthy  (the database is reachable as eventflow_app)
Invoke-RestMethod http://localhost:5000/health/live    # status: Healthy  (process only, no database)
```

`/health/ready` answers **503** `{"status":"Unhealthy"}` if `DefaultConnection` is missing or wrong. The response
never contains details; the API log says `Database is not configured.` or `Database is unreachable.`.
The first request after Neon scaled to zero can take a few seconds (the API retries transient failures).

## Step 10: verify in the Neon console

- **Tables** view: 53 tables (52 plus `__EFMigrationsHistory`, which has 2 rows). `permissions` has 41 rows,
  `role_permissions` 83, `system_settings` contains `currency.default` = `"LKR"`. With demo data: 9 users, 6 venues,
  30 equipment items and 10 events.
- **SQL Editor** (runs as the owner), optional checks:

```sql
SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal;                      -- 19
SELECT conname FROM pg_constraint WHERE contype = 'x';                       -- the 2 ex_venue_* constraints
SELECT has_table_privilege('eventflow_app', 'audit_logs', 'UPDATE');         -- false
SELECT has_table_privilege('eventflow_app', 'venues', 'SELECT');             -- true
```

## Step 11: clean up the session

```powershell
Remove-Item Env:EVENTFLOW_MIGRATIONS_URL
```

Then close the PowerShell window.

## Repeating this on the production branch later

1. Create or select the production branch in Neon. It has its **own** hosts and its own `neondb_owner` password.
2. Run steps 2 to 5 against it, with a **different** `eventflow_app` password (step 4).
3. Seed **reference data only** (`db-seed.ps1` without `-Demo`, with `ASPNETCORE_ENVIRONMENT` unset). The demo
   seed refuses to run outside Development.
4. Don't put production secrets in your development user-secrets. Use a separate PowerShell session and set the
   values for that session only, as environment variables (`$env:ConnectionStrings__MigrationsConnection`, built
   from a `Read-Host -AsSecureString` prompt as above). The hosted API gets `ConnectionStrings__DefaultConnection`
   from the hosting platform's secret store (Phase 19).

## Every later migration

```powershell
.\scripts\db\db-migrate.ps1
.\scripts\db\db-grant.ps1       # always, after every migration
```

Migration 5 (`DeviceTokenSessions`, Phase 12) only changes `device_tokens`; run the two commands above (or the wizard)
before starting a Phase 12 API against an existing database.

Developers who add a migration also regenerate the reference script (a test fails if it is stale):

```powershell
cd backend
dotnet ef migrations script --idempotent --project src/EventFlow.Infrastructure --startup-project src/EventFlow.Infrastructure --output ../docs/db/migrations.sql -- --offline
```

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `ConnectionStrings:MigrationsConnection is not configured` | Step 1 was skipped or used another project. Run it with `--project backend/src/EventFlow.Api`. |
| `EVENTFLOW_MIGRATIONS_URL is not set` | Step 3 was done in another PowerShell window. Repeat it in this one. |
| `Docker is not running` | Start Docker Desktop and wait until it is ready. |
| `password authentication failed` | Wrong password, or the pooled host was used where the direct host is required (or the reverse). |
| `permission denied for table …` in the API | `db-grant.ps1` was not run after the last migration. |
| `Demo data can only be seeded in the Development environment` | Set `$env:ASPNETCORE_ENVIRONMENT = 'Development'` (development branch only). |
| First request slow or one transient failure | Neon was scaled to zero; the API retries automatically. |

Rolling back (`.\scripts\db\db-migrate.ps1 -Target InitialSchema`, or `-Target 0` for everything) **drops** the
affected objects and, for `0`, all data. Never do this on production without a Neon branch or backup to restore from.

## Production branch (Phase 19, safe procedure since Phase 20A)

The wizard normally saves its connection strings in the **EventFlow.Api user-secrets**, i.e. the settings your local development API reads. For
production never do that. Use a separate store and production mode:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/db/neon-setup.ps1 -Production -SecretsId eventflow-production
```

- `-SecretsId <name>` selects a separate store (`dotnet user-secrets --id <name>`); `-Production` requires it, and refuses the development store's id. (The old hidden
  `-TestUserSecretsId` still works as an alias.) Your development store is only *read*, once, to refuse a production host that equals a development host; it is never written.
- Prompts: the two Neon URLs for branch `production` (direct = pooling OFF, pooled = pooling ON, database `eventflow`, owner role `neondb_owner`), then you must **type the word `production`** (not `y`).
  No demo password is asked: demo data is never seeded in production. Before step 9 it asks whether the wizard may start the API on this machine in Development mode against production
  (answer `n` to skip; then check `GET /health/ready` on the hosted API after the first deploy).
- The runtime role `eventflow_app` gets a random 40-character password. **It exists only in the `-SecretsId` store** (not in the Neon console; the console can reset it, which would
  also work). At the end the wizard prints what to do: copy `ConnectionStrings:DefaultConnection` into the host dashboard only, keep `ConnectionStrings:MigrationsConnection` (owner) until the first
  administrator exists (`create-admin`, [DEPLOYMENT.md](DEPLOYMENT.md) step 4), then `dotnet user-secrets clear --id eventflow-production`.
- **Warning:** `dotnet user-secrets list` prints every secret in clear text. Never paste its output anywhere (chat, tickets, documents, files). Read a value on your own screen and copy only what you need into the host dashboard.
- Verify later with `... -VerifyOnly -Production -SecretsId eventflow-production` (reads that store). Expected: 54 tables in the public schema (53 data tables + `__EFMigrationsHistory`), 10 migrations
  ending in `DataProtectionKeys`, 0 demo users, roles and permissions above zero, `eventflow_app` can read and cannot UPDATE `audit_logs`.
- Tests that need no Neon: `powershell -ExecutionPolicy Bypass -File scripts/db/tests/neon-setup.tests.ps1`.

The schema now has 10 migrations (10 = `DataProtectionKeys`, one new table). Make a Neon backup branch before applying new migrations ([RUNBOOK.md](RUNBOOK.md) §3).
