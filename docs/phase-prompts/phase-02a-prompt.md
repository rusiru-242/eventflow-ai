# EventFlow AI — Phase 02, Part A: Database Design (NO CODE YET)

## Step 0 — Close Phase 01
1. In docs/PROJECT_PROGRESS.md set Phase 01 to "Done" (note: "Local checks, CI and Android emulator verified"). Set Phase 02 to "In progress".
2. Commit: docs: mark phase 01 done
3. Create an annotated tag on the Phase 01 closing commit: git tag -a phase-01 -m "Phase 01 complete"
Do not push.

## Context
EventFlow AI (see CLAUDE.md). Phase 02 builds the complete PostgreSQL schema on Neon using EF Core Code-First (Npgsql). Part A is DESIGN ONLY: you will write docs/DATABASE_DESIGN.md and then STOP. Do not add packages, entities, DbContext or migrations in Part A.

## Inspect first
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, and the backend solution structure. Report anything that conflicts with this prompt.

## Global conventions (must follow)
- PostgreSQL on Neon; EF Core with Npgsql; snake_case names (EFCore.NamingConventions).
- Primary keys: uuid, generated in the application as UUIDv7. Public ticket codes are separate random tokens, never the PK.
- Timestamps: timestamptz in UTC. Every table has created_at, updated_at; mutable aggregates also created_by, updated_by (nullable uuid → users).
- Money: numeric(14,2). Never float/real/double. Budgets carry currency char(3).
- Enumerations: text + CHECK constraint (mapped to C# enums with string conversion). Do not use native PG enums.
- Soft delete (deleted_at) ONLY on events, venues, equipment, with partial unique indexes WHERE deleted_at IS NULL. Financial records, reservations, allocations and audit rows are never deleted.
- Optimistic concurrency: PostgreSQL xmin as EF concurrency token on every mutable aggregate root.
- Foreign keys: index every FK. Default ON DELETE RESTRICT; CASCADE only for pure child rows (e.g. role_permissions, venue_feature_links). Never cascade into financial, reservation, approval, AI or audit data.
- Time windows: tstzrange, half-open [start, end).
- ASP.NET Core Identity tables renamed to users, roles, user_roles, user_claims, user_logins, user_tokens, role_claims (the last four are standard Identity support tables).

## Tables (48 + Identity support tables)
Design every column (name, type, nullability, default), PK, FKs with delete behaviour, unique/partial indexes, CHECK constraints and other indexes. Minimum required content per table is given below; add columns you justify, and list each addition.

### Identity & access
1. users (Identity user; uuid key; email unique normalized; lockout fields)
2. roles
3. user_roles
4. permissions: code unique (e.g. "events.create"), module, description
5. role_permissions: PK (role_id, permission_id)
6. refresh_tokens: user_id, token_hash (SHA-256) unique, family_id, expires_at, created_by_ip, revoked_at, revoke_reason, replaced_by_token_id
7. user_profiles: user_id PK/FK, first_name, last_name, phone, avatar_url, time_zone

### Events
8. event_categories: name unique, slug unique, is_active
9. events: organizer_id, category_id, title, slug (partial unique), description, status CHECK (Draft, Submitted, Planning, PlanningFailed, ProposalReady, UnderReview, ChangesRequested, Approved, Scheduled, Published, Completed, Cancelled, Rejected), starts_at, ends_at (CHECK ends_at > starts_at), time_zone, expected_attendance (>= 0), visibility (Public, Private), published_at, cancelled_at, cancellation_reason, deleted_at
10. event_requests: event_id, version (unique per event), objectives, requirements jsonb, preferred_window tstzrange, expected_attendance, budget_limit numeric, submitted_by, submitted_at
11. event_status_history: event_id, from_status, to_status, changed_by, reason, changed_at

### Attendance
12. ticket_types: event_id, name, price (>= 0), capacity (> 0), sold (>= 0, CHECK sold <= capacity), sales_starts_at, sales_ends_at
13. event_registrations: event_id, user_id, ticket_type_id, status (Registered, Cancelled), registered_at, cancelled_at; partial unique (event_id, user_id) WHERE status = 'Registered'
14. waitlist: event_id, user_id, ticket_type_id, position, promoted_at; partial unique (event_id, user_id) WHERE promoted_at IS NULL
15. tickets: registration_id unique, code unique (random, URL-safe), status (Valid, Used, Cancelled), issued_at
16. check_ins: ticket_id unique, checked_in_at, checked_in_by, device_info

### Venues
17. venues: name, slug (partial unique), description, address_line1/2, city, country, capacity (> 0), hourly_rate, daily_rate nullable, time_zone, manager_id nullable, is_active, deleted_at
18. venue_features: code unique, name
19. venue_feature_links: PK (venue_id, feature_id), notes
20. venue_blocks: venue_id, during tstzrange, reason, created_by
21. venue_reservations: venue_id, event_id, during tstzrange, status (Held, Confirmed, Released, Cancelled), hold_expires_at, proposal_id nullable, price, confirmed_by, confirmed_at
   REQUIRED: btree_gist extension + EXCLUDE USING gist (venue_id WITH =, during WITH &&) WHERE (status IN ('Held','Confirmed')). Also EXCLUDE on venue_blocks per venue. Block-vs-reservation overlap across the two tables must be prevented by a trigger that raises an error with a distinct SQLSTATE/message; design that trigger.

### Equipment & resources
22. equipment_categories: name unique
23. equipment: category_id, name, sku (partial unique), description, unit_of_measure, total_quantity (>= 0), daily_rate, is_serialized, is_active, deleted_at
24. equipment_units: equipment_id, serial_number unique, status (Available, InUse, Maintenance, Retired)
25. resource_allocations: equipment_id, event_id, quantity (> 0), during tstzrange, status (Held, Confirmed, Released, Cancelled), proposal_id nullable
   (Quantity-vs-stock is enforced in the application with SELECT ... FOR UPDATE on the equipment row in Phase 07; document this. Add a gist index on (equipment_id, during).)
26. resource_movements: allocation_id, equipment_unit_id nullable, type (CheckOut, Return, Damaged, Lost), quantity, occurred_at, performed_by, notes

### Budget
27. event_budgets: event_id unique, currency char(3), total_limit, status (Draft, Locked), locked_at
28. budget_items: budget_id, category (Venue, Equipment, Catering, Staffing, Marketing, Other), description, quantity numeric(12,2), unit_cost, amount, source (Manual, AIProposal), proposal_item_id nullable; CHECK amount >= 0
29. expenses: budget_id, budget_item_id nullable, amount (> 0), incurred_at, description, recorded_by, receipt_attachment_id nullable
30. budget_rules: code unique, name, rule_type, parameters jsonb, severity (Warning, Blocking), is_active

### AI
31. ai_workflows: event_id, event_request_id, status (Queued, Running, Succeeded, Failed, TimedOut, Cancelled), started_at, finished_at, error, triggered_by, model, tokens_used
32. ai_workflow_steps: workflow_id, step_key (unique per workflow — idempotency for callbacks), agent, status, started_at, finished_at, summary jsonb
33. ai_proposals: workflow_id, event_id, version (unique per event), schema_version, payload jsonb, status (Draft, Validated, Invalid, UnderReview, Approved, Rejected, Superseded, Executed), executed_at — immutable after creation except status/executed_at
34. ai_proposal_items: proposal_id, item_type (Venue, Equipment, Cost), venue_id, equipment_id, quantity, starts_at, ends_at, amount, rank, notes; CHECK that the right FK is set for each item_type
35. ai_validation_results: proposal_id, rule_code, severity (Info, Warning, Blocking), passed, message, details jsonb
36. ai_tool_calls: workflow_id, agent, tool_name, arguments jsonb, status_code, result_bytes, duration_ms, called_at

### Approvals
37. approval_policies: name, applies_to (Proposal, ManualEvent), condition jsonb, required_role_id, min_approvals (>= 1), sort_order, is_active
38. approval_requests: event_id, proposal_id nullable, status (Pending, Approved, Rejected, ChangesRequested, Cancelled), requested_by, requested_at, closed_at
39. approval_decisions: request_id, approver_id, role_id, decision (Approve, Reject, RequestChanges), comment (required for Reject/RequestChanges — CHECK), is_override, decided_at; unique (request_id, approver_id)

### Platform
40. notifications: user_id, type, title, body, data jsonb, read_at; index (user_id, read_at, created_at)
41. notification_preferences: PK (user_id, channel, type), channel (InApp, Email, Push), enabled
42. device_tokens: user_id, token unique, platform (Android, iOS, Web), last_seen_at
43. audit_logs: occurred_at, actor_id nullable, actor_type (User, System, AIService), action, entity_type, entity_id, changes jsonb, ip_address, correlation_id; append-only
44. outbox_messages: type, payload jsonb, occurred_at, processed_at, attempts, last_error, next_attempt_at; index for unprocessed rows
45. idempotency_keys: PK (key, user_id), endpoint, request_hash, response_status, response_body jsonb, expires_at
46. system_settings: key PK, value jsonb, updated_by
47. contact_messages: name, email, subject, message, handled_at
48. file_attachments: owner_id, entity_type, entity_id, file_name, content_type, size_bytes, storage_key

## Database roles (design only; Neon setup is done by the human)
- The Neon owner role (neondb_owner) is the migrator (runs migrations, owns the schema).
- An application role eventflow_app is created by SQL (CREATE ROLE ... LOGIN) — not via the Neon console, because console roles get elevated privileges. Grant it SELECT/INSERT/UPDATE/DELETE on all tables EXCEPT: audit_logs gets SELECT/INSERT only. Design a script scripts/sql/create-app-role.sql (placeholder password variable, never a real secret) and a post-migration grants script.

## Seed design
- Reference seed (all environments, idempotent): roles (Attendee, EventOrganizer, VenueManager, ResourceManager, EventApprover, SystemAdministrator), the full permission list per the matrix below, role→permission mapping, event categories, venue features, equipment categories, default budget rules, default approval policies.
- Demo seed (Development only, idempotent): one user per role (passwords from configuration/user-secrets, never in code), 6 venues, 30 equipment items, 10 events across different statuses, sample registrations.

Permission matrix to encode:
- Guest (not a stored role): browse public events.
- Attendee: register, manage own registrations/tickets.
- EventOrganizer: create/edit own events, submit AI planning requests, view own proposals, manage own budget, check in for own events, view own attendee lists, execute own approved proposals.
- VenueManager: manage venues/features/blocks, confirm reservations, check in.
- ResourceManager: manage equipment/stock/movements, confirm allocations.
- EventApprover: decide assigned approvals, execute approved proposals, view budgets/venues/equipment. Cannot decide approvals for events they organize.
- SystemAdministrator: everything, including users, roles, settings, budget rules, approval policies, audit logs, AI monitoring.
All authenticated staff roles can also register for events as attendees.

## Deliverable for Part A
Write docs/DATABASE_DESIGN.md containing:
1. Conventions (as above, confirmed or with reasoned changes)
2. A Mermaid ER diagram (may be split by domain)
3. For every table: a column table (name | type | null | default | notes), keys, indexes, constraints, delete behaviour
4. The exclusion constraints and the block/reservation trigger (SQL shown)
5. The concurrency strategy per contested resource (venues, equipment, ticket capacity, approvals)
6. Database roles and grants
7. Seed data design, including the full permission code list and role mapping table
8. Migration plan: list of migrations in order (initial schema; extensions + exclusion constraints + triggers via raw SQL; grants are a separate script, not a migration)
9. Open questions / decisions for the human, with your recommendation for each

Also save this prompt as docs/phase-prompts/phase-02a-prompt.md.

Commit: docs(db): add complete database design for review

Then STOP and report:
1. Summary
2. Every table added beyond the list or every column you added, with reasons
3. Deviations from the conventions, with reasons
4. Open questions

Do NOT start implementation until the human sends Part B.
