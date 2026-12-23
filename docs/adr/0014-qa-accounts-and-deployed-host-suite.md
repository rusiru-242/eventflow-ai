# 0014. QA accounts and the deployed-host suite

Status: accepted (Phase 20A)

## Context
Phase 20 needs automated checks of a deployed host, by role, without demo accounts (production has none) and without leaving credentials around.

## Decision
- QA accounts are created by an **operator command** (`qa-users create`), not an API endpoint: it needs the owner connection string and the database host typed again. Passwords are random and exist only in an owner-only file outside any git work tree.
- QA accounts are **disabled, never deleted** (`qa-users disable`: permanent lockout, security stamp changed, refresh tokens revoked): 83 foreign keys refer to users and the audit log is append-only.
- The suite (`frontend/e2e/qa`, Playwright plus API calls) refuses any host not in `QA_ALLOWED_HOSTS`, is read-only unless `QA_ALLOW_WRITES=1`, reads credentials only from that file, and scrubs passwords from its report and artifacts. Data it creates is named `QA <run id>` and removed by a cleanup step through the API.
- The web client keeps a non-secret `session-hint` flag so anonymous visitors do not trigger a refresh request that can only answer 401.

## Consequences
A QA run on production leaves audit rows, disabled accounts and cancelled or rejected QA events. That is accepted; use staging where possible. The 10-sign-ins-a-minute limit shapes the suite (paced role sign-ins, one retry).
