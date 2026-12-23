# Administrator guide

For the person running an EventFlow AI installation. Operations (deploy, rollback, backup, secrets) are in [RUNBOOK.md](RUNBOOK.md) and [DEPLOYMENT.md](DEPLOYMENT.md); this page is about the application's own admin area.

## First administrator
There are no default accounts in production. Create the first one from your own computer with the operator command in [DEPLOYMENT.md](DEPLOYMENT.md) section 2 (`create-admin`, which needs the database owner connection string once). Sign in, then change nothing else until you have set a long unique password.

## Overview and system health
*Overview* counts users by role, events by status, pending approvals, expiring holds, shortages and the outbox. *System health* shows: database, background jobs (last run and outcome), the outbox (pending, dead letters), the AI service, and **E-mail delivery** (`DISABLED` until a sender is configured, then counters). Dead letters or a failing job turn the page Degraded: see the RUNBOOK.

## Users and roles
- *Users:* search, create **staff accounts** (they get a link to set their own password), change roles, lock and unlock. Locking ends the person's sessions.
- You cannot remove your own administrator role or lock the last administrator.
- *Roles:* the six system roles and their permissions. A change needs a written reason, is audited, and takes effect for current sessions within about a minute.
- Venue managers are assigned per venue (*Venues*, assign manager). A venue manager with no venues sees nothing.

## Approval policies and budget rules
- *Approval policies* decide who must approve and how many approvals are needed. First matching policy by sort order wins. The seeded set: *Manual event* (1 approval) and *Standard proposal* (1), *High-value proposal* (2, budget over 1,000,000 LKR). Add a policy for manual events above a threshold if you want two approvals there too.
- *Budget rules* are the checks the organizer's budget is held to. Each is a Warning or a Blocking rule.

## Settings
*Settings* (one page, saved together): platform name, contact address, approval reminder hours, whether notification e-mails are on. Settings are versioned: if someone else saved first you are asked to reload.

## Audit log
Every important action (sign-ins, decisions, role and setting changes, exports) is recorded: who, what, when, from where, with before and after values. Filter by actor, action, entity or date; export a range as CSV (the export is itself recorded; at most 31 days at a time). Audit rows cannot be edited or deleted.

## AI
*AI workflows* and the run monitor show every AI run: status, tokens, attempts, failure code, never the prompt or raw model text. AI launches **off** (rule-based) in production until you configure a provider (RUNBOOK section 5, "Switching on Gemini"). The free Gemini tier is refused in production. AI only proposes; a person applies every change.

## Contact messages
Messages from the public contact form are listed; mark them handled.

## Accounts used for testing
The QA command creates seven disposable accounts and disables them again ([QA_STAGING.md](QA_STAGING.md)). A disabled account stays in the list, locked, because the audit trail refers to it.
