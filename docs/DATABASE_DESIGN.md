# EventFlow AI — Database Design

> **Status:** Implemented in Phase 02 (Part B). The review decisions are recorded in §9 and applied throughout.
> **Scope:** the complete PostgreSQL schema on Neon, built with EF Core Code-First (Npgsql): 48 domain tables plus
> 4 ASP.NET Core Identity support tables, **52 tables in all**.
> Only the ASP.NET Core API connects to this database (CLAUDE.md rule 3).

## Contents
1. [Conventions](#1-conventions)
2. [ER diagrams](#2-er-diagrams)
3. [Table specifications](#3-table-specifications)
4. [Exclusion constraints and triggers](#4-exclusion-constraints-and-triggers)
5. [Concurrency strategy](#5-concurrency-strategy)
6. [Database roles and grants](#6-database-roles-and-grants)
7. [Seed data design](#7-seed-data-design)
8. [Migration plan](#8-migration-plan)
9. [Open questions](#9-open-questions)
10. [Change log against the Phase 02 brief](#10-change-log-against-the-phase-02-brief)

---

## 1. Conventions

| Topic | Rule |
|---|---|
| Engine | Neon PostgreSQL (PG 16+), EF Core 10 with `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.x |
| Naming | `snake_case` for tables, columns, keys and indexes through `EFCore.NamingConventions` (`UseSnakeCaseNamingConvention()`). Prefixes: `pk_`, `fk_`, `ix_` (index), `ux_` (unique index), `ck_` (check), `ex_` (exclusion), `tg_` (trigger), `fn_` (function). |
| Schema | `public` |
| Primary keys | `uuid`, generated **in the application** as UUIDv7 (`Guid.CreateVersion7()`), with no database default. They sort by time, which keeps B-tree inserts local. Public ticket codes are separate random tokens and never the PK. *Exception:* `user_claims.id` and `role_claims.id` are `integer` identity columns, because ASP.NET Core Identity fixes them (see §10). |
| Timestamps | `timestamptz`, always UTC. The CLR type is `DateTime` (`Kind=Utc`), because Npgsql maps `tstzrange` to `NpgsqlRange<DateTime>` and one type should be used throughout (see Q17). |
| Standard columns | **Every** table has `created_at` and `updated_at` (`timestamptz NOT NULL DEFAULT now()`), set by an EF `SaveChanges` interceptor. The DB default is a safety net for raw SQL. On append-only tables `updated_at` always equals `created_at`. |
| Authorship | Mutable aggregates also have `created_by` and `updated_by` (`uuid NULL → users.id`, `ON DELETE RESTRICT`). NULL means a system or AI actor. |
| Money | `numeric(14,2)`. Never `float`, `real` or `double`. Every monetary amount has a currency `char(3)` on its own row or its parent row, checked with `CHECK (currency ~ '^[A-Z]{3}$')` (ISO 4217). Platform default currency: **LKR** (`system_settings` key `currency.default`). One currency per event, enforced by the app; no FX conversion in v1 (Q1). |
| Quantities | `integer` for countable stock. `numeric(12,2)` for budget line quantities, which can be fractional (e.g. 2.5 days). |
| Enumerations | `varchar(32)` with `CHECK (col IN (...))`, mapped to C# enums with `HasConversion<string>()`. No native PG enums. A small model-builder helper generates the CHECK from the enum, so the two cannot drift apart. |
| JSON | `jsonb`, `NOT NULL DEFAULT '{}'::jsonb` unless stated otherwise. |
| Time windows | `tstzrange`, half-open `[start, end)`. Every range column gets the **bounded half-open check** below, written `HOR(col)` in this document. |
| Soft delete | **Only** `events`, `venues` and `equipment` have `deleted_at timestamptz NULL`. They get an EF global query filter and partial unique indexes `WHERE deleted_at IS NULL`. Financial records, reservations, allocations, approvals, AI data and audit rows are never deleted. |
| Optimistic concurrency | The PostgreSQL system column `xmin` is the EF concurrency token on every mutable aggregate: `builder.Property<uint>("xmin").IsRowVersion()`. It needs no DDL. A conflict raises `DbUpdateConcurrencyException`, which the API maps to `409` ProblemDetails. |
| Foreign keys | Every FK is indexed, either by its own index or as the leading column of a PK or unique index. **Exception (Q5):** `created_by` and `updated_by` keep their FKs but get no index. `ON DELETE RESTRICT` is the default. `CASCADE` applies only to pure child rows (listed per table). Nothing ever cascades into financial, reservation, approval, AI or audit data. |
| Text | `varchar(n)` (EF `HasMaxLength`) where a limit is meaningful. `text` for free-form prose. |
| Identity tables | Renamed to `users`, `roles`, `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`. |

**Bounded half-open range check**, used wherever this document says `HOR(col)`:
```sql
CHECK (NOT isempty(col) AND NOT lower_inf(col) AND NOT upper_inf(col)
       AND lower_inc(col) AND NOT upper_inc(col))
```

**Column profiles**, used in every table below:

| Profile | Columns added to the table | Used for |
|---|---|---|
| **S** (standard) | `id uuid PK` (UUIDv7, app-generated) · `created_at` · `updated_at` | append-only or immutable rows |
| **M** (mutable aggregate) | Profile S + `created_by uuid NULL FK→users RESTRICT` + `updated_by uuid NULL FK→users RESTRICT` + `xmin` concurrency token | rows that are edited after creation |
| **T** (timestamps only) | `created_at` · `updated_at` (the table has a composite or natural key) | join and preference tables |

The column tables in §3 list only the columns **beyond** the profile. The `created_by` and `updated_by` FKs are
**not** indexed (decision Q5).

---

## 2. ER diagrams

Split by domain. Relationships only; full columns are in §3. `created_by` and `updated_by` links to `users` are
left out to keep the diagrams readable.

### 2.1 Identity & access
```mermaid
erDiagram
    users ||--o{ user_roles : has
    roles ||--o{ user_roles : grants
    users ||--o{ user_claims : has
    users ||--o{ user_logins : has
    users ||--o{ user_tokens : has
    roles ||--o{ role_claims : has
    roles ||--o{ role_permissions : has
    permissions ||--o{ role_permissions : "granted via"
    users ||--o{ refresh_tokens : owns
    refresh_tokens |o--o| refresh_tokens : "replaced by"
    users ||--|| user_profiles : has
```

### 2.2 Events & attendance
```mermaid
erDiagram
    users ||--o{ events : organizes
    event_categories ||--o{ events : classifies
    events ||--o{ event_requests : "planning versions"
    events ||--o{ event_status_history : tracks
    events ||--o{ ticket_types : offers
    ticket_types ||--o{ event_registrations : "registered as"
    events ||--o{ event_registrations : has
    users ||--o{ event_registrations : makes
    ticket_types ||--o{ waitlist : queues
    users ||--o{ waitlist : waits
    event_registrations ||--o| tickets : issues
    tickets ||--o| check_ins : "checked in by"
```

### 2.3 Venues & equipment
```mermaid
erDiagram
    venues ||--o{ venue_feature_links : has
    venue_features ||--o{ venue_feature_links : "linked to"
    venues ||--o{ venue_blocks : "blocked by"
    venues ||--o{ venue_reservations : reserved
    events ||--o{ venue_reservations : books
    ai_proposals |o--o{ venue_reservations : "executed into"
    users |o--o{ venues : manages
    equipment_categories ||--o{ equipment : groups
    equipment ||--o{ equipment_units : "serialized as"
    equipment ||--o{ resource_allocations : allocated
    events ||--o{ resource_allocations : uses
    ai_proposals |o--o{ resource_allocations : "executed into"
    resource_allocations ||--o{ resource_movements : moves
    equipment_units |o--o{ resource_movements : "moved unit"
```

### 2.4 Budget
```mermaid
erDiagram
    events ||--o| event_budgets : has
    event_budgets ||--o{ budget_items : contains
    ai_proposal_items |o--o{ budget_items : "source of"
    event_budgets ||--o{ expenses : records
    budget_items |o--o{ expenses : "charged to"
    file_attachments |o--o{ expenses : receipt
    budget_rules }o--o{ ai_validation_results : "evaluated as (by code)"
```

### 2.5 AI & approvals
```mermaid
erDiagram
    events ||--o{ ai_workflows : runs
    event_requests ||--o{ ai_workflows : triggers
    ai_workflows ||--o{ ai_workflow_steps : has
    ai_workflows ||--o{ ai_tool_calls : logs
    ai_workflows ||--o{ ai_proposals : produces
    events ||--o{ ai_proposals : "proposed for"
    ai_proposals ||--o{ ai_proposal_items : contains
    venues |o--o{ ai_proposal_items : "proposed venue"
    equipment |o--o{ ai_proposal_items : "proposed equipment"
    ai_proposals ||--o{ ai_validation_results : "validated by"
    roles ||--o{ approval_policies : "required role"
    approval_policies |o--o{ approval_requests : "produced"
    events ||--o{ approval_requests : requires
    ai_proposals |o--o{ approval_requests : "subject of"
    approval_requests ||--o{ approval_decisions : receives
    users ||--o{ approval_decisions : decides
```

### 2.6 Platform
```mermaid
erDiagram
    users ||--o{ notifications : receives
    users ||--o{ notification_preferences : sets
    users ||--o{ device_tokens : registers
    users |o--o{ audit_logs : "acts in"
    users ||--o{ idempotency_keys : sends
    users |o--o{ system_settings : updates
    users |o--o{ contact_messages : handles
    users ||--o{ file_attachments : owns
```
`outbox_messages` has no foreign keys.

---

## 3. Table specifications

Abbreviations: **PK** primary key · **FK** foreign key · **UX** unique index · **IX** index ·
**CK** check · **EX** exclusion constraint. "→ RESTRICT" or "→ CASCADE" gives the `ON DELETE` behaviour.
Columns marked ➕ are additions beyond the brief; each one is justified in its notes and listed in §10.

### 3.1 Identity & access

#### 1. `users` (Identity user): Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_name | varchar(256) | no | | Identity. Set to the email. |
| normalized_user_name | varchar(256) | no | | Identity |
| email | varchar(256) | no | | |
| normalized_email | varchar(256) | no | | Identity's upper-invariant form |
| email_confirmed | boolean | no | false | |
| password_hash | text | yes | | NULL for external-login-only users |
| security_stamp | text | yes | | Identity. Rotated on credential changes. |
| concurrency_stamp | text | yes | | Identity's own token, kept alongside `xmin` |
| phone_number | varchar(32) | yes | | Identity. The **only** phone column (Q3). |
| phone_number_confirmed | boolean | no | false | |
| two_factor_enabled | boolean | no | false | |
| lockout_end | timestamptz | yes | | |
| lockout_enabled | boolean | no | true | |
| access_failed_count | integer | no | 0 | `CK access_failed_count >= 0` |
- **UX** `ux_users_normalized_email (normalized_email)`, `ux_users_normalized_user_name (normalized_user_name)`.
- `created_by` and `updated_by` are self-referencing (NULL for self-registration).
- Users are **never hard-deleted**; deactivation uses lockout (see Q16 on anonymisation).

#### 2. `roles`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(256) | no | | Identity |
| normalized_name | varchar(256) | no | | Identity |
| concurrency_stamp | text | yes | | Identity |
| description ➕ | varchar(500) | yes | | Shown in the admin UI |
| is_system ➕ | boolean | no | false | True for the 6 seeded roles. The API refuses to rename or delete them. |
- **UX** `ux_roles_normalized_name (normalized_name)`.

#### 3. `user_roles`: Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | FK → users **CASCADE** (pure child) |
| role_id | uuid | no | | FK → roles **CASCADE** (pure child) |
- **PK** `(user_id, role_id)` · **IX** `ix_user_roles_role_id`.

#### 3a. `user_claims` (Identity support): Profile T + int key
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | integer | no | identity | PK (Identity requirement) |
| user_id | uuid | no | | FK → users **CASCADE** |
| claim_type | varchar(256) | yes | | |
| claim_value | text | yes | | |
- **IX** `ix_user_claims_user_id`.

#### 3b. `user_logins` (Identity support): Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| login_provider | varchar(128) | no | | PK part |
| provider_key | varchar(128) | no | | PK part |
| provider_display_name | varchar(256) | yes | | |
| user_id | uuid | no | | FK → users **CASCADE** |
- **PK** `(login_provider, provider_key)` · **IX** `ix_user_logins_user_id`.

#### 3c. `user_tokens` (Identity support): Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | PK part; FK → users **CASCADE** |
| login_provider | varchar(128) | no | | PK part |
| name | varchar(128) | no | | PK part |
| value | text | yes | | e.g. the authenticator key (encrypted at application level in Phase 03) |
- **PK** `(user_id, login_provider, name)`.

#### 3d. `role_claims` (Identity support): Profile T + int key
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | integer | no | identity | PK |
| role_id | uuid | no | | FK → roles **CASCADE** |
| claim_type | varchar(256) | yes | | |
| claim_value | text | yes | | |
- **IX** `ix_role_claims_role_id`. Permissions live in `role_permissions`, not in role claims.

#### 4. `permissions`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| code | varchar(100) | no | | e.g. `events.create`. `CK code ~ '^[a-z_]+\.[a-z_]+$'`. |
| module | varchar(50) | no | | e.g. `events` |
| description | varchar(500) | no | | |
- **UX** `ux_permissions_code (code)` · **IX** `ix_permissions_module`.
- Seeded reference data (§7). Codes are referenced from C# constants.

#### 5. `role_permissions`: Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| role_id | uuid | no | | FK → roles **CASCADE** |
| permission_id | uuid | no | | FK → permissions **CASCADE** |
- **PK** `(role_id, permission_id)` · **IX** `ix_role_permissions_permission_id`.

#### 6. `refresh_tokens`: Profile S + xmin
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | FK → users RESTRICT |
| token_hash | bytea | no | | SHA-256 of the opaque token. `CK octet_length(token_hash) = 32`. The raw token is never stored. |
| family_id | uuid | no | | Rotation chain. Detecting reuse revokes the whole family. |
| expires_at | timestamptz | no | | |
| created_by_ip | inet | yes | | |
| revoked_at | timestamptz | yes | | |
| revoke_reason | varchar(100) | yes | | e.g. `Rotated`, `ReuseDetected`, `Logout`, `AdminRevoked` |
| replaced_by_token_id | uuid | yes | | FK → refresh_tokens RESTRICT (self) |
- **UX** `ux_refresh_tokens_token_hash` · **IX** `ix_refresh_tokens_user_id`, `ix_refresh_tokens_family_id`,
  `ix_refresh_tokens_replaced_by_token_id`, `ix_refresh_tokens_expires_at` (cleanup).
- **CK** `expires_at > created_at`; `CK (revoked_at IS NULL) = (revoke_reason IS NULL)`.
- Security records with no `created_by` or `updated_by` (the owner is `user_id`). `xmin` guards rotation (§5.6).

#### 7. `user_profiles`: Profile T + xmin
(The `phone` column from the brief was removed by decision Q3; use `users.phone_number`.)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | **PK**, FK → users **CASCADE** (1:1 pure child) |
| first_name | varchar(100) | no | | |
| last_name | varchar(100) | no | | |
| avatar_url | varchar(2048) | yes | | |
| time_zone | varchar(64) | no | `'UTC'` | IANA name, validated by the app (`TimeZoneInfo.FindSystemTimeZoneById`) |

### 3.2 Events

#### 8. `event_categories`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(100) | no | | |
| slug | varchar(100) | no | | `CK slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'` |
| is_active | boolean | no | true | |
- **UX** `ux_event_categories_name`, `ux_event_categories_slug`.

#### 9. `events`: Profile M + soft delete
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| organizer_id | uuid | no | | FK → users RESTRICT |
| category_id | uuid | no | | FK → event_categories RESTRICT |
| title | varchar(200) | no | | |
| slug | varchar(200) | no | | Slug-format CK (as above) |
| description | text | yes | | |
| status | varchar(32) | no | `'Draft'` | CK in (`Draft`, `Submitted`, `Planning`, `PlanningFailed`, `ProposalReady`, `UnderReview`, `ChangesRequested`, `Approved`, `Scheduled`, `Published`, `Completed`, `Cancelled`, `Rejected`) |
| starts_at | timestamptz | **yes** | | Nullable while the event is being planned (see §10 D1 and Q2) |
| ends_at | timestamptz | **yes** | | |
| time_zone | varchar(64) | no | `'UTC'` | IANA name of the event's local time zone |
| expected_attendance | integer | no | 0 | `CK >= 0` |
| visibility | varchar(32) | no | `'Private'` | CK in (`Public`, `Private`) |
| published_at | timestamptz | yes | | |
| cancelled_at | timestamptz | yes | | |
| cancellation_reason | text | yes | | |
| deleted_at | timestamptz | yes | | soft delete |
- **UX** `ux_events_slug (slug) WHERE deleted_at IS NULL`.
- **IX** `ix_events_organizer_id`, `ix_events_category_id`, `ix_events_status`,
  `ix_events_public_listing (starts_at) WHERE deleted_at IS NULL AND visibility = 'Public' AND status = 'Published'`.
- **CK** `ck_events_dates`: `(starts_at IS NULL AND ends_at IS NULL) OR (starts_at IS NOT NULL AND ends_at IS NOT NULL AND ends_at > starts_at)`.
- **CK** `ck_events_dates_required`: `status NOT IN ('Approved','Scheduled','Published','Completed') OR starts_at IS NOT NULL`.
- **CK** `ck_events_published`: `status <> 'Published' OR published_at IS NOT NULL`.
- **CK** `ck_events_cancelled`: `(status = 'Cancelled') = (cancelled_at IS NOT NULL)`.
- Status transitions are validated by a state machine in the Domain layer. Each transition writes `event_status_history` in the same transaction.

#### 10. `event_requests`: Profile S (immutable version)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| version | integer | no | | `CK version > 0`. App assigns `max+1` under an event row lock. |
| objectives | text | no | | |
| requirements | jsonb | no | `'{}'` | Structured requirements (capacity, features, equipment wishes) |
| preferred_window | tstzrange | yes | | `HOR(preferred_window)` when not null |
| expected_attendance | integer | no | | `CK >= 0` |
| budget_limit | numeric(14,2) | yes | | `CK >= 0` |
| currency ➕ | char(3) | yes | | Money needs a currency. `CK (budget_limit IS NULL) = (currency IS NULL)`, plus ISO format CK. |
| submitted_by | uuid | no | | FK → users RESTRICT |
| submitted_at | timestamptz | no | | |
- **UX** `ux_event_requests_event_id_version (event_id, version)` (also serves as the FK index) · **IX** `ix_event_requests_submitted_by`.
- Each resubmission after `ChangesRequested` creates a new version. Rows are never updated.

#### 11. `event_status_history`: Profile S (append-only)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| from_status | varchar(32) | yes | | NULL for creation. Same CK list as `events.status`. |
| to_status | varchar(32) | no | | Same CK list |
| changed_by | uuid | yes | | FK → users RESTRICT. NULL = system or AI workflow. |
| reason | text | yes | | |
| changed_at | timestamptz | no | | |
- **IX** `ix_event_status_history_event_id_changed_at (event_id, changed_at)`, `ix_event_status_history_changed_by`.

### 3.3 Attendance

#### 12. `ticket_types`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| name | varchar(100) | no | | |
| price | numeric(14,2) | no | 0 | `CK price >= 0` |
| currency ➕ | char(3) | no | | Money needs a currency (ISO CK) |
| capacity | integer | no | | `CK capacity > 0` |
| sold | integer | no | 0 | `CK sold >= 0`, `CK sold <= capacity` |
| sales_starts_at | timestamptz | yes | | |
| sales_ends_at | timestamptz | yes | | `CK sales_ends_at > sales_starts_at` when both are set |
- **UX** `ux_ticket_types_event_id_name (event_id, name)` (also the FK index).
- `sold` is a counter maintained atomically (§5.3).

#### 13. `event_registrations`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| user_id | uuid | no | | FK → users RESTRICT |
| ticket_type_id | uuid | no | | FK → ticket_types RESTRICT. The app checks it belongs to `event_id`. |
| status | varchar(32) | no | `'Registered'` | CK in (`Registered`, `Cancelled`) |
| registered_at | timestamptz | no | | |
| cancelled_at | timestamptz | yes | | `CK (status = 'Cancelled') = (cancelled_at IS NOT NULL)` |
- **UX** `ux_event_registrations_active (event_id, user_id) WHERE status = 'Registered'`.
- **IX** `ix_event_registrations_event_id_status (event_id, status)` (FK index and attendee lists), `ix_event_registrations_user_id`, `ix_event_registrations_ticket_type_id`.

#### 14. `waitlist`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| user_id | uuid | no | | FK → users RESTRICT |
| ticket_type_id | uuid | no | | FK → ticket_types RESTRICT |
| position | integer | no | | `CK position > 0`. Assigned under a lock on the ticket type row (§5.3). |
| promoted_at | timestamptz | yes | | Set when a seat frees up and a registration is created |
- **UX** `ux_waitlist_active (event_id, user_id) WHERE promoted_at IS NULL`,
  `ux_waitlist_ticket_type_id_position (ticket_type_id, position)` (also the FK index).
- **IX** `ix_waitlist_user_id`, `ix_waitlist_next (ticket_type_id, position) WHERE promoted_at IS NULL`.
- Leaving the waitlist is a **hard delete**. This is not financial, reservation or audit data; the audit log keeps the trail.

#### 15. `tickets`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| registration_id | uuid | no | | FK → event_registrations RESTRICT |
| code | varchar(32) | no | | 128-bit CSPRNG value, base64url (22 chars). Never the PK. Bearer secret (see Q7). |
| status | varchar(32) | no | `'Valid'` | CK in (`Valid`, `Used`, `Cancelled`) |
| issued_at | timestamptz | no | | |
- **UX** `ux_tickets_registration_id`, `ux_tickets_code`.
- The QR payload is `ticket id + code`, signed with `Qr__SigningKey` (Phase 05/12). The DB stores no signature.

#### 16. `check_ins`: Profile S (immutable)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| ticket_id | uuid | no | | FK → tickets RESTRICT |
| checked_in_at | timestamptz | no | | |
| checked_in_by | uuid | no | | FK → users RESTRICT |
| device_info | varchar(256) | yes | | User-agent or device id; never a token |
- **UX** `ux_check_ins_ticket_id` (one check-in per ticket; a duplicate scan returns `409`) · **IX** `ix_check_ins_checked_in_by`.

### 3.4 Venues

#### 17. `venues`: Profile M + soft delete
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(200) | no | | |
| slug | varchar(200) | no | | Slug-format CK |
| description | text | yes | | |
| address_line1 | varchar(200) | no | | |
| address_line2 | varchar(200) | yes | | |
| city | varchar(100) | no | | |
| region ➕ | varchar(100) | yes | | State or province; needed for many addresses |
| postal_code ➕ | varchar(20) | yes | | Complete postal address |
| country | char(2) | no | | ISO 3166-1 alpha-2, `CK country ~ '^[A-Z]{2}$'` |
| capacity | integer | no | | `CK capacity > 0` |
| hourly_rate | numeric(14,2) | no | | `CK >= 0` |
| daily_rate | numeric(14,2) | yes | | `CK >= 0` |
| currency ➕ | char(3) | no | | Currency of the rates (ISO CK) |
| time_zone | varchar(64) | no | | IANA |
| manager_id | uuid | yes | | FK → users RESTRICT (see Q8) |
| is_active | boolean | no | true | Bookable flag, separate from soft delete |
| deleted_at | timestamptz | yes | | |
- **UX** `ux_venues_slug (slug) WHERE deleted_at IS NULL` · **IX** `ix_venues_manager_id`, `ix_venues_city`.

#### 18. `venue_features`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| code | varchar(50) | no | | `CK code ~ '^[A-Z0-9_]+$'` (e.g. `PROJECTOR`) |
| name | varchar(100) | no | | |
- **UX** `ux_venue_features_code`.

#### 19. `venue_feature_links`: Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| venue_id | uuid | no | | FK → venues **CASCADE** (pure child) |
| feature_id | uuid | no | | FK → venue_features **CASCADE** (pure child) |
| notes | varchar(500) | yes | | |
- **PK** `(venue_id, feature_id)` · **IX** `ix_venue_feature_links_feature_id`.

#### 20. `venue_blocks`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| venue_id | uuid | no | | FK → venues RESTRICT |
| during | tstzrange | no | | `HOR(during)` |
| reason | varchar(500) | no | | e.g. maintenance |
- **EX** `ex_venue_blocks_no_overlap` (§4). Its GiST index also serves as the FK index.
- `created_by` comes from profile M. Blocks can be deleted (calendar entries, not reservations); deletions are audited.

#### 21. `venue_reservations`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| venue_id | uuid | no | | FK → venues RESTRICT |
| event_id | uuid | no | | FK → events RESTRICT |
| during | tstzrange | no | | `HOR(during)` |
| status | varchar(32) | no | `'Held'` | CK in (`Held`, `Confirmed`, `Released`, `Cancelled`) |
| hold_expires_at | timestamptz | yes | | `CK status <> 'Held' OR hold_expires_at IS NOT NULL` |
| proposal_id | uuid | yes | | FK → ai_proposals RESTRICT |
| price | numeric(14,2) | no | | `CK price >= 0` |
| currency ➕ | char(3) | no | | Money needs a currency |
| confirmed_by | uuid | yes | | FK → users RESTRICT |
| confirmed_at | timestamptz | yes | | `CK status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)` |
- **EX** `ex_venue_reservations_no_overlap` (§4) and the block-overlap trigger (§4).
- **IX** `ix_venue_reservations_event_id`, `ix_venue_reservations_proposal_id`, `ix_venue_reservations_confirmed_by`,
  `ix_venue_reservations_hold_expiry (hold_expires_at) WHERE status = 'Held'` (used by the expiry job).
- Never deleted. Released and cancelled rows stay as history.

### 3.5 Equipment & resources

#### 22. `equipment_categories`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(100) | no | | |
- **UX** `ux_equipment_categories_name`.

#### 23. `equipment`: Profile M + soft delete
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| category_id | uuid | no | | FK → equipment_categories RESTRICT |
| name | varchar(200) | no | | |
| sku | varchar(64) | no | | |
| description | text | yes | | |
| unit_of_measure | varchar(20) | no | `'unit'` | |
| total_quantity | integer | no | 0 | `CK >= 0`. For serialized items the app keeps it equal to the count of non-retired units. |
| daily_rate | numeric(14,2) | no | 0 | `CK >= 0` |
| currency ➕ | char(3) | no | | Currency of `daily_rate` |
| is_serialized | boolean | no | false | |
| is_active | boolean | no | true | |
| deleted_at | timestamptz | yes | | |
- **UX** `ux_equipment_sku (sku) WHERE deleted_at IS NULL` · **IX** `ix_equipment_category_id`.

#### 24. `equipment_units`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| equipment_id | uuid | no | | FK → equipment RESTRICT |
| serial_number | varchar(100) | no | | |
| status | varchar(32) | no | `'Available'` | CK in (`Available`, `InUse`, `Maintenance`, `Retired`) |
- **UX** `ux_equipment_units_equipment_id_serial_number (equipment_id, serial_number)` (per item, decision Q6) · **IX** `ix_equipment_units_equipment_id_status`.

#### 25. `resource_allocations`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| equipment_id | uuid | no | | FK → equipment RESTRICT |
| event_id | uuid | no | | FK → events RESTRICT |
| quantity | integer | no | | `CK quantity > 0` |
| during | tstzrange | no | | `HOR(during)` |
| status | varchar(32) | no | `'Held'` | CK in (`Held`, `Confirmed`, `Released`, `Cancelled`) |
| hold_expires_at ➕ | timestamptz | yes | | Same hold semantics as venue reservations. `CK status <> 'Held' OR hold_expires_at IS NOT NULL`. |
| proposal_id | uuid | yes | | FK → ai_proposals RESTRICT |
| confirmed_by ➕ | uuid | yes | | FK → users RESTRICT. The ResourceManager confirms allocations (permission matrix). |
| confirmed_at ➕ | timestamptz | yes | | `CK status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)` |
- **IX** `ix_resource_allocations_equipment_id_during` **USING gist (equipment_id, during)**, created in raw SQL (§4) and also serving as the FK index;
  `ix_resource_allocations_event_id`, `ix_resource_allocations_proposal_id`, `ix_resource_allocations_confirmed_by`,
  `ix_resource_allocations_hold_expiry (hold_expires_at) WHERE status = 'Held'`.
- Stock is **not** enforced by a constraint. Phase 07 enforces it in the application under
  `SELECT … FOR UPDATE` on the `equipment` row (§5.2). Never deleted.

#### 26. `resource_movements`: Profile S (immutable ledger)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| allocation_id | uuid | no | | FK → resource_allocations RESTRICT |
| equipment_unit_id | uuid | yes | | FK → equipment_units RESTRICT. Required by the app for serialized equipment. |
| type | varchar(32) | no | | CK in (`CheckOut`, `Return`, `Damaged`, `Lost`) |
| quantity | integer | no | | `CK quantity > 0`; `CK equipment_unit_id IS NULL OR quantity = 1` |
| occurred_at | timestamptz | no | | |
| performed_by | uuid | no | | FK → users RESTRICT |
| notes | text | yes | | |
- **IX** `ix_resource_movements_allocation_id`, `ix_resource_movements_equipment_unit_id`, `ix_resource_movements_performed_by`.

### 3.6 Budget

#### 27. `event_budgets`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| currency | char(3) | no | | ISO CK |
| total_limit | numeric(14,2) | no | | `CK >= 0` |
| status | varchar(32) | no | `'Draft'` | CK in (`Draft`, `Locked`) |
| locked_at | timestamptz | yes | | `CK (status = 'Locked') = (locked_at IS NOT NULL)` |
| locked_by ➕ | uuid | yes | | FK → users RESTRICT. Who locked it (accountability for a financial state change). |
- **UX** `ux_event_budgets_event_id` · **IX** `ix_event_budgets_locked_by`. Never deleted.
- When the budget is locked, the app rejects changes to `budget_items` (see Q13 for a DB guard).

#### 28. `budget_items`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| budget_id | uuid | no | | FK → event_budgets RESTRICT |
| category | varchar(32) | no | | CK in (`Venue`, `Equipment`, `Catering`, `Staffing`, `Marketing`, `Other`) |
| description | varchar(500) | no | | |
| quantity | numeric(12,2) | no | 1 | `CK quantity > 0` |
| unit_cost | numeric(14,2) | no | | `CK unit_cost >= 0` |
| amount | numeric(14,2) | no | | `CK amount >= 0`; `CK amount = round(quantity * unit_cost, 2)` (Q13) |
| source | varchar(32) | no | `'Manual'` | CK in (`Manual`, `AIProposal`) |
| proposal_item_id | uuid | yes | | FK → ai_proposal_items RESTRICT. `CK source <> 'AIProposal' OR proposal_item_id IS NOT NULL`. |
| source_ref ➕ | varchar(100) | yes | | Phase 08: the suggestion a line was accepted from (`reservation:<id>` or `allocation:<id>`) |
| removed_at ➕ | timestamptz | yes | | Phase 08: when the line was removed; a removed line no longer counts |
| removed_by ➕ | uuid | yes | | Phase 08: FK → users RESTRICT. `CK ck_budget_items_removed: (removed_at IS NULL) = (removed_by IS NULL)` |
- **IX** `ix_budget_items_budget_id_category (budget_id, category)`, `ix_budget_items_proposal_item_id`,
  `ix_budget_items_removed_by` · **UX** `ux_budget_items_budget_id_source_ref (budget_id, source_ref) WHERE source_ref
  IS NOT NULL AND removed_at IS NULL` (one live line per suggestion). Never deleted (see Q4): removing a line sets
  `removed_at`/`removed_by`.

#### 29. `expenses`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| budget_id | uuid | no | | FK → event_budgets RESTRICT. Currency is the budget's currency. |
| budget_item_id | uuid | yes | | FK → budget_items RESTRICT. The app checks the same budget. |
| amount | numeric(14,2) | no | | `CK amount > 0` |
| incurred_at | timestamptz | no | | |
| description | varchar(500) | no | | |
| recorded_by | uuid | no | | FK → users RESTRICT |
| receipt_attachment_id | uuid | yes | | FK → file_attachments RESTRICT |
- **IX** `ix_expenses_budget_id_incurred_at`, `ix_expenses_budget_item_id`, `ix_expenses_recorded_by`, `ix_expenses_receipt_attachment_id`. Never deleted.

#### 30. `budget_rules`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| code | varchar(100) | no | | `CK code ~ '^[A-Z0-9_]+$'` |
| name | varchar(200) | no | | |
| rule_type | varchar(32) | no | | CK in (`TotalWithinLimit`, `CategoryShareMax`, `ItemAmountMax`, `ContingencyMin`). This set is a proposal; Phase 08/16 may extend it in a migration. |
| parameters | jsonb | no | `'{}'` | Shape per `rule_type`, validated by the app |
| severity | varchar(32) | no | | CK in (`Warning`, `Blocking`) |
| is_active | boolean | no | true | |
- **UX** `ux_budget_rules_code`.

### 3.7 AI

#### 31. `ai_workflows`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| event_request_id | uuid | no | | FK → event_requests RESTRICT |
| kind ➕ | varchar(32) | no | `'planning'` | CK in (`planning`, `venue_search`, `resource_search`). What the run is for (migration 7) |
| status | varchar(32) | no | `'Queued'` | CK in (`Queued`, `Running`, `Succeeded`, `Failed`, `TimedOut`, `Cancelled`, `AwaitingReview`) |
| progress_step ➕ | varchar(64) | yes | | Last step the AI service reported |
| progress_percent ➕ | integer | no | 0 | `CK BETWEEN 0 AND 100` |
| attempt_count ➕ | integer | no | 0 | Dispatch attempts; `CK >= 0` |
| dispatch_id ➕ | uuid | yes | | Current dispatch (the outbox message id); callbacks for another are refused |
| correlation_id ➕ | varchar(64) | yes | | Request id shared by both services' logs |
| started_at | timestamptz | yes | | |
| finished_at | timestamptz | yes | | `CK finished_at IS NULL OR (started_at IS NOT NULL AND finished_at >= started_at)` |
| error | text | yes | | Sanitised message only; never prompts or secrets |
| triggered_by | uuid | yes | | FK → users RESTRICT. NULL = system retry. |
| model | varchar(100) | yes | | e.g. the provider's model id |
| tokens_used | integer | no | 0 | `CK >= 0` |
- **IX** `ix_ai_workflows_event_id`, `ix_ai_workflows_event_request_id`, `ix_ai_workflows_triggered_by`,
  `ix_ai_workflows_active (started_at) WHERE status IN ('Queued','Running')` (timeout watchdog),
  `ux_ai_workflows_one_active_per_event_kind (event_id, kind) WHERE status IN ('Queued','Running')` (at most one active run per event and kind; migration 7 replaced `ux_ai_workflows_one_active_per_event`).

#### 32. `ai_workflow_steps`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| workflow_id | uuid | no | | FK → ai_workflows RESTRICT |
| step_key | varchar(100) | no | | Idempotency key sent with AI-service callbacks |
| agent | varchar(64) | no | | e.g. `planning`, `venue`, `resource`, `budget` |
| status | varchar(32) | no | `'Pending'` | CK in (`Pending`, `Running`, `Succeeded`, `Failed`, `Skipped`) |
| started_at | timestamptz | yes | | |
| finished_at | timestamptz | yes | | Same CK as workflows |
| summary | jsonb | no | `'{}'` | |
| error ➕ | text | yes | | Per-step failure reason, so a failed step can be diagnosed without searching tool calls |
- **UX** `ux_ai_workflow_steps_workflow_id_step_key (workflow_id, step_key)` (also the FK index).

#### 33. `ai_proposals`: Profile M (immutable except status and execution)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| workflow_id | uuid | no | | FK → ai_workflows RESTRICT |
| event_id | uuid | no | | FK → events RESTRICT |
| version | integer | no | | `CK version > 0` |
| schema_version | varchar(20) | no | | Payload contract version, e.g. `1.0` |
| payload | jsonb | no | | The full proposal as produced by the AI service |
| status | varchar(32) | no | `'Draft'` | CK in (`Draft`, `Validated`, `Invalid`, `UnderReview`, `Approved`, `Rejected`, `Superseded`, `Executed`) |
| executed_at | timestamptz | yes | | `CK (status = 'Executed') = (executed_at IS NOT NULL)` |
| executed_by ➕ | uuid | yes | | FK → users RESTRICT. Execution is a privileged human action, so record who did it. |
- **UX** `ux_ai_proposals_event_id_version (event_id, version)` · **IX** `ix_ai_proposals_workflow_id`, `ix_ai_proposals_executed_by`.
- Immutability is enforced by trigger `tg_ai_proposals_immutable` (§4.4). Only `status`, `executed_at`,
  `executed_by`, `updated_at` and `updated_by` may change.

#### 34. `ai_proposal_items`: Profile S (immutable)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| proposal_id | uuid | no | | FK → ai_proposals RESTRICT |
| item_type | varchar(32) | no | | CK in (`Venue`, `Equipment`, `Cost`) |
| venue_id | uuid | yes | | FK → venues RESTRICT |
| equipment_id | uuid | yes | | FK → equipment RESTRICT |
| quantity | integer | yes | | `CK quantity IS NULL OR quantity > 0` |
| starts_at | timestamptz | yes | | |
| ends_at | timestamptz | yes | | `CK ends_at IS NULL OR starts_at IS NULL OR ends_at > starts_at` |
| amount | numeric(14,2) | yes | | `CK amount IS NULL OR amount >= 0`. Currency comes from the payload or event budget. |
| cost_category ➕ | varchar(32) | yes | | Same CK list as `budget_items.category`. Needed to turn a `Cost` item into a `budget_items` row. |
| rank | integer | no | 1 | `CK rank > 0`. Alternatives are ranked; 1 is preferred. |
| notes | text | yes | | |
- **CK** `ck_ai_proposal_items_type_shape`:
  ```sql
  (item_type = 'Venue'     AND venue_id IS NOT NULL AND equipment_id IS NULL
                           AND starts_at IS NOT NULL AND ends_at IS NOT NULL AND cost_category IS NULL)
  OR (item_type = 'Equipment' AND equipment_id IS NOT NULL AND venue_id IS NULL
                           AND quantity IS NOT NULL AND starts_at IS NOT NULL AND ends_at IS NOT NULL
                           AND cost_category IS NULL)
  OR (item_type = 'Cost'   AND venue_id IS NULL AND equipment_id IS NULL
                           AND amount IS NOT NULL AND cost_category IS NOT NULL)
  ```
- **IX** `ix_ai_proposal_items_proposal_id_item_type_rank`, `ix_ai_proposal_items_venue_id`, `ix_ai_proposal_items_equipment_id`.

#### 35. `ai_validation_results`: Profile S (immutable)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| proposal_id | uuid | no | | FK → ai_proposals RESTRICT |
| rule_code | varchar(100) | no | | A `budget_rules.code` or a built-in validator code (no FK, because built-ins have no row) |
| severity | varchar(32) | no | | CK in (`Info`, `Warning`, `Blocking`) |
| passed | boolean | no | | |
| message | varchar(1000) | no | | |
| details | jsonb | no | `'{}'` | |
- **IX** `ix_ai_validation_results_proposal_id`.

#### 36. `ai_tool_calls`: Profile S (append-only)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| workflow_id | uuid | no | | FK → ai_workflows RESTRICT |
| agent | varchar(64) | no | | |
| tool_name | varchar(100) | no | | |
| arguments | jsonb | no | `'{}'` | **Redacted** by the API before storage (no tokens or PII beyond ids; see Q15) |
| status_code | integer | yes | | HTTP status of the API call the tool made |
| result_bytes | integer | yes | | `CK >= 0` |
| duration_ms | integer | yes | | `CK >= 0` |
| called_at | timestamptz | no | | |
- **IX** `ix_ai_tool_calls_workflow_id_called_at`.

### 3.8 Approvals

#### 37. `approval_policies`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(200) | no | | |
| applies_to | varchar(32) | no | | CK in (`Proposal`, `ManualEvent`) |
| condition | jsonb | no | `'{}'` | `{}` = always applies. Otherwise a small predicate DSL, e.g. `{"all":[{"field":"budget.total","op":"gt","value":10000}]}`. |
| required_role_id | uuid | no | | FK → roles RESTRICT |
| min_approvals | integer | no | 1 | `CK min_approvals >= 1` |
| sort_order | integer | no | 100 | Evaluated in ascending order; the first matching policy wins |
| is_active | boolean | no | true | |
- **IX** `ix_approval_policies_required_role_id`, `ix_approval_policies_active (applies_to, sort_order) WHERE is_active`.

#### 38. `approval_requests`: Profile M
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| event_id | uuid | no | | FK → events RESTRICT |
| proposal_id | uuid | yes | | FK → ai_proposals RESTRICT. NULL for `ManualEvent` requests. |
| policy_id ➕ | uuid | yes | | FK → approval_policies RESTRICT. Which policy produced the request (traceability). |
| required_role_id ➕ | uuid | no | | FK → roles RESTRICT. **Copied** from the policy at creation, so later policy edits don't change open requests. |
| min_approvals ➕ | integer | no | | Copied from the policy. `CK >= 1`. |
| status | varchar(32) | no | `'Pending'` | CK in (`Pending`, `Approved`, `Rejected`, `ChangesRequested`, `Cancelled`) |
| requested_by | uuid | no | | FK → users RESTRICT |
| requested_at | timestamptz | no | | |
| closed_at | timestamptz | yes | | `CK (status = 'Pending') = (closed_at IS NULL)` |
- **UX** `ux_approval_requests_one_pending_per_event (event_id) WHERE status = 'Pending'`.
- **IX** `ix_approval_requests_event_id`, `ix_approval_requests_proposal_id`, `ix_approval_requests_policy_id`,
  `ix_approval_requests_required_role_id`, `ix_approval_requests_requested_by`,
  `ix_approval_requests_pending (required_role_id, requested_at) WHERE status = 'Pending'` (approver inbox).

#### 39. `approval_decisions`: Profile S (immutable)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| request_id | uuid | no | | FK → approval_requests RESTRICT |
| approver_id | uuid | no | | FK → users RESTRICT |
| role_id | uuid | no | | FK → roles RESTRICT. The role the approver acted under. |
| decision | varchar(32) | no | | CK in (`Approve`, `Reject`, `RequestChanges`) |
| comment | text | yes | | `CK decision = 'Approve' OR (comment IS NOT NULL AND length(btrim(comment)) > 0)` |
| is_override | boolean | no | false | Admin override (requires `approvals.override`) |
| decided_at | timestamptz | no | | |
- **UX** `ux_approval_decisions_request_id_approver_id (request_id, approver_id)` (also the FK index).
- **IX** `ix_approval_decisions_approver_id`, `ix_approval_decisions_role_id`.
- The rule "an approver cannot decide on an event they organize" is enforced in the application (§5.4, Q10).

### 3.9 Platform

#### 40. `notifications`: Profile S
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | FK → users RESTRICT |
| type | varchar(100) | no | | e.g. `approval.requested` |
| title | varchar(200) | no | | |
| body | text | no | | |
| data | jsonb | no | `'{}'` | Deep-link ids |
| read_at | timestamptz | yes | | The only mutable field (last write wins; no concurrency token needed) |
- **IX** `ix_notifications_user_id_read_at_created_at (user_id, read_at, created_at)` (also the FK index).

#### 41. `notification_preferences`: Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | FK → users **CASCADE** (pure child) |
| channel | varchar(32) | no | | CK in (`InApp`, `Email`, `Push`) |
| type | varchar(100) | no | | Notification type, or `*` for all |
| enabled | boolean | no | true | |
- **PK** `(user_id, channel, type)`.

#### 42. `device_tokens`: Profile S
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| user_id | uuid | no | | FK → users **CASCADE** (pure child) |
| token_hash | bytea | no | `''` | SHA-256 of the provider token; how a registration is found again |
| token | varchar(512) | yes | | FCM/APNs token, needed to send. **NULL once revoked.** Never logged, audited or returned |
| platform | varchar(32) | no | | CK in (`Android`, `iOS`) |
| session_id | uuid | yes | | Refresh-token family that registered it (no FK: a family is not a table). Ending that session revokes the row |
| last_seen_at | timestamptz | no | | |
| revoked_at | timestamptz | yes | | |
- **UX** `ux_device_tokens_user_id_token_hash` · **IX** `ix_device_tokens_token_hash`, `ix_device_tokens_session_id`.

The token is stored as received: it is useless without the provider's server credentials, which are not in the
database, and encrypting it would need a key shared by every API instance.

#### 43. `audit_logs`: Profile S (append-only)
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| occurred_at | timestamptz | no | | |
| actor_id | uuid | yes | | FK → users RESTRICT |
| actor_type | varchar(32) | no | | CK in (`User`, `System`, `AIService`) |
| action | varchar(100) | no | | e.g. `event.status_changed` |
| entity_type | varchar(100) | no | | |
| entity_id | varchar(100) | no | | **text, not uuid**, because some keys are composite or natural (e.g. `system_settings.key`) |
| changes | jsonb | no | `'{}'` | Before/after of changed fields. Secrets and hashes are never included. |
| ip_address | inet | yes | | |
| correlation_id | varchar(64) | yes | | Request trace id |
- **IX** `ix_audit_logs_entity (entity_type, entity_id, occurred_at)`, `ix_audit_logs_actor_id_occurred_at`,
  `ix_audit_logs_correlation_id`, `ix_audit_logs_occurred_at` **USING brin** (append-only time series).
- Append-only: the app role gets `SELECT, INSERT` only (§6), plus trigger `tg_audit_logs_append_only` (§4.3).

#### 44. `outbox_messages`: Profile S
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| type | varchar(200) | no | | Message type name |
| payload | jsonb | no | | |
| occurred_at | timestamptz | no | | |
| processed_at | timestamptz | yes | | |
| attempts | integer | no | 0 | `CK >= 0` |
| last_error | text | yes | | |
| next_attempt_at | timestamptz | no | `now()` | |
- **IX** `ix_outbox_messages_unprocessed (next_attempt_at) WHERE processed_at IS NULL`.
- **IX** `ix_outbox_messages_processed_at (processed_at) WHERE processed_at IS NOT NULL` (retention, migration 4).
- **IX** `ix_outbox_messages_approval_reminder ((payload->>'approvalRequestId'), occurred_at) WHERE type = 'approval.reminder'` (migration 4).
- Retention: `CleanupProcessedOutbox` deletes processed rows older than `Notifications:OutboxRetention` (30 days by
  default, at least 7 because reminders read earlier reminders). Unprocessed rows, including dead letters
  (`attempts >= MaxAttempts`), are never deleted automatically.
- Dispatched with `FOR UPDATE SKIP LOCKED` (§5.7). No FKs.

#### 45. `idempotency_keys`: Profile T
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| key | varchar(100) | no | | PK part (from the `Idempotency-Key` header) |
| user_id | uuid | no | | PK part; FK → users RESTRICT |
| endpoint | varchar(200) | no | | e.g. `POST /api/v1/registrations` |
| request_hash | bytea | no | | SHA-256 of the canonical request body. A mismatch returns `422`. |
| response_status | integer | yes | | NULL while in flight |
| response_body | jsonb | yes | | |
| expires_at | timestamptz | no | | |
- **PK** `(key, user_id)` · **IX** `ix_idempotency_keys_user_id`, `ix_idempotency_keys_expires_at` (cleanup job).

#### 46. `system_settings`: Profile T + xmin
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| key | varchar(100) | no | | **PK**. `CK key ~ '^[a-z0-9_.]+$'`. |
| value | jsonb | no | | **Never secrets**; those come from env vars or user-secrets |
| updated_by | uuid | yes | | FK → users RESTRICT |
- **IX** `ix_system_settings_updated_by`.

#### 47. `contact_messages`: Profile S
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| name | varchar(200) | no | | |
| email | varchar(256) | no | | |
| subject | varchar(200) | no | | |
| message | text | no | | `CK length(message) <= 10000` |
| handled_at | timestamptz | yes | | |
| handled_by ➕ | uuid | yes | | FK → users RESTRICT. Accountability for the admin handling it. |
- **IX** `ix_contact_messages_unhandled (created_at) WHERE handled_at IS NULL`, `ix_contact_messages_handled_by`.

#### 48. `file_attachments`: Profile S
| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| owner_id | uuid | no | | FK → users RESTRICT (uploader) |
| entity_type | varchar(100) | no | | Polymorphic owner, e.g. `Expense` (no FK) |
| entity_id | uuid | no | | |
| file_name | varchar(255) | no | | Original name, sanitised |
| content_type | varchar(127) | no | | |
| size_bytes | bigint | no | | `CK size_bytes > 0` |
| storage_key | varchar(500) | no | | Object-storage key; never a public URL |
- **UX** `ux_file_attachments_storage_key` · **IX** `ix_file_attachments_entity (entity_type, entity_id)`, `ix_file_attachments_owner_id`.

---

## 4. Exclusion constraints and triggers

These are created in migration 2 (raw SQL, §8), because the EF model cannot express them. Integration tests
(Part B) check that each one exists and behaves correctly.

### 4.1 Extension and exclusion constraints
```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;   -- lets GiST index the uuid "=" operator

-- No two active (Held/Confirmed) reservations may overlap for the same venue.
ALTER TABLE venue_reservations
  ADD CONSTRAINT ex_venue_reservations_no_overlap
  EXCLUDE USING gist (venue_id WITH =, during WITH &&)
  WHERE (status IN ('Held', 'Confirmed'));

-- No two blocks may overlap for the same venue.
ALTER TABLE venue_blocks
  ADD CONSTRAINT ex_venue_blocks_no_overlap
  EXCLUDE USING gist (venue_id WITH =, during WITH &&);

-- Availability lookups for equipment (stock itself is enforced in the app; see §5.2).
CREATE INDEX ix_resource_allocations_equipment_id_during
  ON resource_allocations USING gist (equipment_id, during);
```
A violation raises SQLSTATE `23P01` (`exclusion_violation`) with the constraint name, which the API maps to `409 Conflict`.
Because ranges are half-open, `[10:00, 12:00)` and `[12:00, 14:00)` do **not** overlap, so back-to-back bookings are allowed.

### 4.2 Block-vs-reservation trigger
An exclusion constraint cannot span two tables, so one trigger function guards both directions.
```sql
CREATE OR REPLACE FUNCTION fn_venue_block_reservation_guard()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
  -- Serialise all block/reservation writes for this venue until the transaction ends.
  -- Without this, two concurrent transactions could each insert a row the other cannot see yet.
  PERFORM pg_advisory_xact_lock(hashtextextended('eventflow:venue:' || NEW.venue_id::text, 0));

  IF TG_TABLE_NAME = 'venue_reservations' THEN
    IF NEW.status IN ('Held', 'Confirmed') AND EXISTS (
         SELECT 1 FROM venue_blocks b
          WHERE b.venue_id = NEW.venue_id
            AND b.during && NEW.during) THEN
      RAISE EXCEPTION 'Venue % is blocked during the requested period %', NEW.venue_id, NEW.during
        USING ERRCODE    = 'EF001',
              CONSTRAINT = 'tg_venue_reservations_block_overlap',
              HINT       = 'venue_reservation_overlaps_block';
    END IF;

  ELSIF TG_TABLE_NAME = 'venue_blocks' THEN
    IF EXISTS (
         SELECT 1 FROM venue_reservations r
          WHERE r.venue_id = NEW.venue_id
            AND r.status IN ('Held', 'Confirmed')
            AND r.during && NEW.during) THEN
      RAISE EXCEPTION 'Venue % has an active reservation overlapping block period %', NEW.venue_id, NEW.during
        USING ERRCODE    = 'EF002',
              CONSTRAINT = 'tg_venue_blocks_reservation_overlap',
              HINT       = 'venue_block_overlaps_reservation';
    END IF;
  END IF;

  RETURN NEW;
END;
$$;

CREATE TRIGGER tg_venue_reservations_block_overlap
  BEFORE INSERT OR UPDATE OF venue_id, during, status ON venue_reservations
  FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();

CREATE TRIGGER tg_venue_blocks_reservation_overlap
  BEFORE INSERT OR UPDATE OF venue_id, during ON venue_blocks
  FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();
```
- **Distinct errors:** `EF001` (a reservation hits a block) and `EF002` (a block hits a reservation). The class
  `EF` is not used by PostgreSQL. Npgsql exposes `PostgresException.SqlState` and `ConstraintName`; the API maps
  both to `409` with distinct ProblemDetails `type` values.
- **Race safety:** the transaction-scoped advisory lock is keyed per venue, so overlapping writes for one venue run
  one at a time. This relies on the default **READ COMMITTED** isolation level: there, each statement in the
  `VOLATILE` function takes a fresh snapshot after the lock is acquired, so it sees rows the other transaction has
  just committed. Writes to venues/reservations must **not** run in REPEATABLE READ or SERIALIZABLE (documented in code).
  Transaction-scoped advisory locks also work through Neon's PgBouncer pooler (transaction mode).
- **Expired holds** still block until they are released. A background job sets `status = 'Released'` for
  `Held` rows with `hold_expires_at < now()` (using the `ix_venue_reservations_hold_expiry` index). The booking
  service also releases expired holds for the target venue in the same transaction before inserting.

### 4.3 Append-only guard for `audit_logs` and the Q12 tables
```sql
CREATE OR REPLACE FUNCTION fn_reject_modification()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  RAISE EXCEPTION '% is append-only', TG_TABLE_NAME
    USING ERRCODE = 'EF003', HINT = 'append_only_table';
END;
$$;

CREATE TRIGGER tg_audit_logs_append_only
  BEFORE UPDATE OR DELETE ON audit_logs
  FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();

CREATE TRIGGER tg_audit_logs_no_truncate
  BEFORE TRUNCATE ON audit_logs
  FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
```
The same pair of triggers (`tg_<table>_append_only` for UPDATE/DELETE, `tg_<table>_no_truncate` for TRUNCATE) is
created on every **Q12 table**: `approval_decisions`, `event_status_history`, `check_ins`, `resource_movements`,
`ai_tool_calls`, `ai_validation_results` and `ai_proposal_items`.
This adds defence in depth on top of the grants: it also stops accidental changes by the owner role. The owner can
still disable the trigger deliberately, for example for a retention job (Q15).

### 4.4 Immutability guard for `ai_proposals`
```sql
CREATE OR REPLACE FUNCTION fn_ai_proposals_immutable()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP = 'DELETE' THEN
    RAISE EXCEPTION 'ai_proposals rows cannot be deleted'
      USING ERRCODE = 'EF004', HINT = 'ai_proposal_immutable';
  END IF;

  IF (NEW.id, NEW.workflow_id, NEW.event_id, NEW.version, NEW.schema_version, NEW.payload,
      NEW.created_at, NEW.created_by)
     IS DISTINCT FROM
     (OLD.id, OLD.workflow_id, OLD.event_id, OLD.version, OLD.schema_version, OLD.payload,
      OLD.created_at, OLD.created_by) THEN
    RAISE EXCEPTION 'ai_proposals % is immutable; only status/execution fields may change', OLD.id
      USING ERRCODE = 'EF004', HINT = 'ai_proposal_immutable';
  END IF;

  RETURN NEW;
END;
$$;

CREATE TRIGGER tg_ai_proposals_immutable
  BEFORE UPDATE OR DELETE ON ai_proposals
  FOR EACH ROW EXECUTE FUNCTION fn_ai_proposals_immutable();
```

### 4.5 Custom SQLSTATE registry
| SQLSTATE | Raised by | API mapping |
|---|---|---|
| `23P01` | exclusion constraints (§4.1) | 409 `venue-conflict` |
| `23505` | unique violation | 409 `duplicate` |
| `23514` | check violation | 422 `validation` |
| `23503` | foreign-key violation | 422 `reference-not-found` |
| `EF001` | reservation overlaps a block | 409 `venue-blocked` |
| `EF002` | block overlaps a reservation | 409 `venue-block-conflict` |
| `EF003` | UPDATE/DELETE/TRUNCATE on an append-only table (`audit_logs` + Q12 tables) | 500 (programming error; logged) |
| `EF004` | change to an immutable proposal | 500 (programming error; logged) |

---

## 5. Concurrency strategy

General rule: every mutable aggregate uses `xmin` optimistic concurrency. A `DbUpdateConcurrencyException`
becomes `409` ProblemDetails, and the client reloads. The contested resources below also need pessimistic or
atomic patterns.

### 5.1 Venues
- **Reservation vs reservation:** `ex_venue_reservations_no_overlap` makes double-booking impossible even if
  application code has a bug.
- **Block vs reservation:** trigger plus a per-venue advisory lock (§4.2).
- **Hold lifecycle:** `Held` (with `hold_expires_at`) → `Confirmed` by a VenueManager (`reservations.confirm`), or
  → `Released` by expiry or proposal rejection, or → `Cancelled`. Confirmation is a conditional update:
  `UPDATE venue_reservations SET status='Confirmed', … WHERE id=$1 AND status='Held' AND hold_expires_at > now()`.
  0 rows affected means `409`.

### 5.2 Equipment (Phase 07)
Inside one READ COMMITTED transaction:
1. `SELECT … FROM equipment WHERE id = $1 FOR UPDATE`. This serialises allocations per equipment item, and it is
   also taken by anything that changes `total_quantity` or unit status.
2. Compute capacity: `total_quantity` for non-serialized items; the count of units with status in
   (`Available`, `InUse`) for serialized items.
3. Compute demand: the **peak** concurrent quantity of `Held` and `Confirmed` allocations overlapping the
   requested `during`, using the GiST index. The first version may use the conservative sum of all overlapping
   allocations (see Q14).
4. Insert the allocation only if `demand + requested <= capacity`; otherwise return `409`.

Because the row lock is held until commit, two allocations for the same item can't both pass the check.

### 5.3 Ticket capacity and waitlist
- **Registering:** in one transaction:
  ```sql
  UPDATE ticket_types SET sold = sold + 1, updated_at = now()
   WHERE id = $1 AND sold < capacity
     AND (sales_starts_at IS NULL OR sales_starts_at <= now())
     AND (sales_ends_at   IS NULL OR sales_ends_at   >  now())
  RETURNING sold;
  ```
  - 1 row: insert the `event_registrations` and `tickets` rows.
  - 0 rows: sold out (or outside the sales window), so offer the waitlist.
  - `ck_ticket_types_sold_le_capacity` is the backstop.
  - `ux_event_registrations_active` blocks duplicate registrations, and the `Idempotency-Key` handles client retries.
- **Cancelling:** set the registration to `Cancelled`, the ticket to `Cancelled`, and `sold = sold - 1` in the same transaction.
  Then promote the next waitlist entry (`ix_waitlist_next`). The promotion runs the registering update above, in
  the same transaction or through the outbox.
- **Waitlist position:** `SELECT … FROM ticket_types WHERE id=$1 FOR UPDATE`, then
  `position = coalesce(max(position), 0) + 1`. `ux_waitlist_ticket_type_id_position` is the backstop.

### 5.4 Approvals and proposal execution
- **One open request per event:** `ux_approval_requests_one_pending_per_event`.
- **Recording a decision:** `SELECT … FROM approval_requests WHERE id=$1 FOR UPDATE`, then check:
  - the request is still `Pending`;
  - the approver holds `required_role_id` and `approvals.decide_assigned` (or `approvals.override`, which sets `is_override = true`);
  - the approver is **not** the event's `organizer_id` (see Q10);
  - `ux_approval_decisions_request_id_approver_id` stops double votes.

  Then insert the decision and close the request when it has `min_approvals` approvals, or on any `Reject` or `RequestChanges`.
- **Event status changes** use the `events.xmin` token, plus a status-history row in the same transaction.
- **Executing a proposal** (idempotent): in one transaction,
  `UPDATE ai_proposals SET status='Executed', executed_at=now(), executed_by=$2 WHERE id=$1 AND status='Approved'`.
  If 1 row is affected, create the venue reservations, resource allocations and budget items. All the guards
  above still apply, so a stale proposal fails safely with `409`. If 0 rows are affected, it was already executed
  or isn't approved. CLAUDE.md rule 6 applies: AI only proposes, and execution needs the backend checks plus human approval.

### 5.5 AI callbacks
Every callback names its dispatch and is applied under the event and run locks; a stale one is refused.
`ux_ai_workflow_steps_workflow_id_step_key` makes callbacks idempotent: `INSERT … ON CONFLICT (workflow_id, step_key) DO NOTHING`,
then a conditional status update. `ux_ai_workflows_one_active_per_event_kind` prevents two concurrent runs of the same kind for one event; a planning, a venue and a resource run may be active together.

### 5.6 Refresh-token rotation (Phase 03)
`UPDATE refresh_tokens SET revoked_at=now(), revoke_reason='Rotated', replaced_by_token_id=$2 WHERE id=$1 AND revoked_at IS NULL`.
If 0 rows are affected, a revoked token was presented, which signals token theft. Revoke the whole `family_id` and return `401`.

### 5.7 Outbox
Workers claim batches with `SELECT … WHERE processed_at IS NULL AND next_attempt_at <= now() ORDER BY next_attempt_at
LIMIT n FOR UPDATE SKIP LOCKED`, so several API instances never process the same message twice.

---

## 6. Database roles and grants

| Role | Created by | Purpose | Used through |
|---|---|---|---|
| `neondb_owner` | Neon (project owner) | **Migrator.** Owns the schema and runs EF migrations and the grants script. | `ConnectionStrings__MigrationsConnection` (direct, non-pooled endpoint, because EF's migration lock needs a session) |
| `eventflow_app` | SQL `CREATE ROLE`, **not** the Neon console (console roles join `neon_superuser`) | Runtime role for the API. Data access (DML) only, no DDL. | `ConnectionStrings__DefaultConnection` (pooled endpoint) |

The AI service, web app and mobile app get **no** database role (CLAUDE.md rule 3).

**Which connection string uses which role (R2):**

| Setting | Role | Neon endpoint | Used by |
|---|---|---|---|
| `ConnectionStrings:MigrationsConnection` | `neondb_owner` | **direct** host (`ep-…`, no `-pooler`) | `dotnet ef database update` (design-time factory), `scripts/db/db-migrate.ps1`, the seed command (default) |
| `EVENTFLOW_MIGRATIONS_URL` (env var, `postgresql://` form, current session only) | `neondb_owner` | **direct** host | `scripts/db/db-create-app-role.ps1`, `scripts/db/db-grant.ps1` (psql in Docker) |
| `ConnectionStrings:DefaultConnection` | `eventflow_app` | **pooled** host (`ep-…-pooler`) | The API at runtime |

Step-by-step instructions are in [NEON_SETUP.md](NEON_SETUP.md). The human has no local psql, so the
`scripts/db/*.ps1` wrappers run `psql` from the official `postgres:17` Docker image with `scripts/sql` mounted
read-only (R3). Connection strings and passwords come only from environment variables or `Read-Host -AsSecureString`.

### 6.1 `scripts/sql/create-app-role.sql` (run once per Neon branch, as the owner)
```sql
-- Usage: scripts/db/db-create-app-role.ps1. The password comes from the environment variable
-- EVENTFLOW_APP_DB_PASSWORD (read with \getenv into the psql variable app_role_pw), never from this file
-- or a command line. Neon requires a strong password for SQL-created roles; generate a long random one.
\set ON_ERROR_STOP on
\getenv app_role_pw EVENTFLOW_APP_DB_PASSWORD

-- Must work as a NON-superuser owner (Neon's neondb_owner): never mention SUPERUSER, REPLICATION or BYPASSRLS.
SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'eventflow_app') AS app_role_exists
\gset
\if :app_role_exists
-- Re-running the script rotates the password.
SELECT format('ALTER ROLE eventflow_app WITH LOGIN PASSWORD %L', :'app_role_pw')
\gexec
\else
SELECT format('CREATE ROLE eventflow_app LOGIN NOCREATEDB NOCREATEROLE PASSWORD %L', :'app_role_pw')
\gexec
\endif

-- Fails if eventflow_app has rolsuper, rolcreaterole, rolcreatedb, rolreplication or rolbypassrls.
DO $$ BEGIN ... RAISE EXCEPTION ... END $$;
ALTER ROLE eventflow_app SET statement_timeout = '30s';
ALTER ROLE eventflow_app SET idle_in_transaction_session_timeout = '60s';

SELECT format('GRANT CONNECT ON DATABASE %I TO eventflow_app', current_database())
\gexec
GRANT USAGE ON SCHEMA public TO eventflow_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
```

### 6.2 `scripts/sql/grant-app-privileges.sql` (run after **every** migration, as the owner; idempotent)
```sql
\set ON_ERROR_STOP on
-- (Everything below this header is plain SQL, so integration tests can execute it.)
BEGIN;
-- Data access on all current tables.
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO eventflow_app;

-- Exception: the audit log is append-only.
REVOKE UPDATE, DELETE, TRUNCATE ON audit_logs FROM eventflow_app;

-- Never-delete tables (decision Q4): no DELETE for the app role.
REVOKE DELETE ON event_budgets, budget_items, expenses, venue_reservations, resource_allocations,
  resource_movements, approval_requests, approval_decisions, ai_workflows, ai_workflow_steps, ai_proposals,
  ai_proposal_items, ai_validation_results, ai_tool_calls, event_status_history, check_ins, tickets,
  event_registrations FROM eventflow_app;

-- Identity's integer identity columns (user_claims, role_claims) need their sequences.
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO eventflow_app;

-- The migrations history is read-only for the app (startup check for pending migrations).
REVOKE ALL ON "__EFMigrationsHistory" FROM eventflow_app;
GRANT SELECT ON "__EFMigrationsHistory" TO eventflow_app;
COMMIT;
```
- I deliberately use **no** `ALTER DEFAULT PRIVILEGES`. A new table stays inaccessible to the app until this
  script runs, so a forgotten grant fails closed and loudly rather than silently granting too much.
- Part B adds an integration test that connects as `eventflow_app` and checks that `UPDATE audit_logs` fails.

---

## 7. Seed data design

Seeding is done by **application seeders**, not migrations (Q11). They run with
`dotnet run --project src/EventFlow.Api -- seed [--demo]` (never at API startup). Every seeder is
**idempotent**: it upserts by natural key (`code`, `normalized_name`, `slug`), never by hard-coded id, and it
never removes rows an admin added.

### 7.1 Reference seed (all environments)

**Roles** (`is_system = true`): `Attendee`, `EventOrganizer`, `VenueManager`, `ResourceManager`,
`EventApprover`, `SystemAdministrator`. Guest is not stored; it means an anonymous request.

**Permissions** (41 codes): `module.action`, where `_own` and `_any` set the scope.

| # | Code | Module | Description |
|---|---|---|---|
| 1 | `events.create` | events | Create an event (as its organizer) |
| 2 | `events.read_own` | events | View events you organize |
| 3 | `events.update_own` | events | Edit your own events, including ticket types |
| 4 | `events.publish_own` | events | Publish your own scheduled events |
| 5 | `events.cancel_own` | events | Cancel your own events |
| 6 | `events.read_any` | events | View any event, including private and draft events |
| 7 | `events.update_any` | events | Edit or cancel any event |
| 8 | `event_categories.manage` | events | Manage event categories |
| 9 | `planning.submit_own` | planning | Submit AI planning requests for your own events |
| 10 | `proposals.read_own` | proposals | View AI proposals for your own events |
| 11 | `proposals.read_any` | proposals | View any AI proposal |
| 12 | `proposals.execute_own` | proposals | Execute approved proposals for your own events |
| 13 | `proposals.execute_any` | proposals | Execute any approved proposal |
| 14 | `registrations.create` | registrations | Register for events |
| 15 | `registrations.manage_own` | registrations | View and cancel your own registrations, tickets and waitlist entries |
| 16 | `attendees.read_own_events` | attendees | View attendee lists of your own events |
| 17 | `attendees.read_any` | attendees | View any attendee list |
| 18 | `checkin.perform_own_events` | checkin | Check in attendees at your own events |
| 19 | `checkin.perform_any` | checkin | Check in attendees at any event |
| 20 | `budgets.manage_own` | budgets | Manage budgets and expenses of your own events |
| 21 | `budgets.read_any` | budgets | View any budget |
| 22 | `budgets.manage_any` | budgets | Manage any budget |
| 23 | `budget_rules.manage` | budgets | Manage budget rules |
| 24 | `venues.read` | venues | View venues, features, blocks and calendars |
| 25 | `venues.manage` | venues | Manage venues, features and blocks |
| 26 | `reservations.read_any` | venues | View all venue reservations |
| 27 | `reservations.confirm` | venues | Confirm or release venue reservations |
| 28 | `equipment.read` | equipment | View equipment, stock and units |
| 29 | `equipment.manage` | equipment | Manage equipment categories, items, units and stock |
| 30 | `movements.record` | equipment | Record equipment movements (check-out, return, damage, loss) |
| 31 | `allocations.read_any` | equipment | View all resource allocations |
| 32 | `allocations.confirm` | equipment | Confirm or release resource allocations |
| 33 | `approvals.decide_assigned` | approvals | Decide approval requests assigned to your role (not your own events) |
| 34 | `approvals.override` | approvals | Override an approval decision (audited) |
| 35 | `approval_policies.manage` | approvals | Manage approval policies |
| 36 | `users.manage` | admin | Manage users and their roles |
| 37 | `roles.manage` | admin | Manage roles and role permissions |
| 38 | `settings.manage` | admin | Manage system settings |
| 39 | `audit.read` | admin | Read audit logs |
| 40 | `ai.monitor` | admin | Monitor AI workflows, steps and tool calls |
| 41 | `contact_messages.manage` | admin | Read and handle contact messages |

Every authenticated user can manage their own profile, notifications and device tokens without a permission check.
Guests can browse public events through anonymous endpoints, which also need no stored permission.

**Role → permission mapping.** ✔ means granted. SystemAdministrator gets **all 41** permissions.

| Permission | Attendee | EventOrganizer | VenueManager | ResourceManager | EventApprover | SystemAdministrator |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| events.create | | ✔ | | | | ✔ |
| events.read_own | | ✔ | | | | ✔ |
| events.update_own | | ✔ | | | | ✔ |
| events.publish_own | | ✔ | | | | ✔ |
| events.cancel_own | | ✔ | | | | ✔ |
| events.read_any | | | | | ✔ | ✔ |
| events.update_any | | | | | | ✔ |
| event_categories.manage | | | | | | ✔ |
| planning.submit_own | | ✔ | | | | ✔ |
| proposals.read_own | | ✔ | | | | ✔ |
| proposals.read_any | | | | | ✔ | ✔ |
| proposals.execute_own | | ✔ | | | | ✔ |
| proposals.execute_any | | | | | ✔ | ✔ |
| registrations.create | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| registrations.manage_own | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| attendees.read_own_events | | ✔ | | | | ✔ |
| attendees.read_any | | | | | | ✔ |
| checkin.perform_own_events | | ✔ | | | | ✔ |
| checkin.perform_any | | | ✔ | | | ✔ |
| budgets.manage_own | | ✔ | | | | ✔ |
| budgets.read_any | | | | | ✔ | ✔ |
| budgets.manage_any | | | | | | ✔ |
| budget_rules.manage | | | | | | ✔ |
| venues.read | | ✔ | ✔ | | ✔ | ✔ |
| venues.manage | | | ✔ | | | ✔ |
| reservations.read_any | | | ✔ | | ✔ | ✔ |
| reservations.confirm | | | ✔ | | | ✔ |
| equipment.read | | ✔ | | ✔ | ✔ | ✔ |
| equipment.manage | | | | ✔ | | ✔ |
| movements.record | | | | ✔ | | ✔ |
| allocations.read_any | | | | ✔ | ✔ | ✔ |
| allocations.confirm | | | | ✔ | | ✔ |
| approvals.decide_assigned | | | | | ✔ | ✔ |
| approvals.override | | | | | | ✔ |
| approval_policies.manage | | | | | | ✔ |
| users.manage | | | | | | ✔ |
| roles.manage | | | | | | ✔ |
| settings.manage | | | | | | ✔ |
| audit.read | | | | | | ✔ |
| ai.monitor | | | | | | ✔ |
| contact_messages.manage | | | | | | ✔ |

Notes on the matrix:
- All staff roles get `registrations.create` and `registrations.manage_own`, so staff can register for events as attendees.
- An `_own` permission is checked against ownership in the backend (`events.organizer_id = current user`).
- EventOrganizer also has `venues.read` and `equipment.read` (decision Q9).
- The rule "an EventApprover cannot decide approvals for events they organize" is not a permission; the decision service enforces it for everyone, administrators and overrides included (§5.4, Q10).

**System settings:** `currency.default` = `"LKR"` (Q1).

**Event categories** (name / slug): Conference `conference` · Workshop `workshop` · Seminar `seminar` ·
Meetup `meetup` · Networking `networking` · Exhibition `exhibition` · Concert `concert` · Sports `sports` ·
Training `training` · Other `other`.

**Venue features** (code / name): `PROJECTOR` Projector · `PA_SYSTEM` PA system · `WIFI` Wi-Fi ·
`WHEELCHAIR_ACCESS` Wheelchair access · `PARKING` Parking · `STAGE` Stage · `AIR_CONDITIONING` Air conditioning ·
`CATERING_KITCHEN` Catering kitchen · `OUTDOOR_AREA` Outdoor area · `LIVE_STREAMING` Live-streaming setup.

**Equipment categories:** Audio · Video & Projection · Lighting · Furniture · Staging · IT & Networking · Signage · Power.

**Default budget rules** (the values are proposals and can be changed in the admin UI):

| code | rule_type | severity | parameters |
|---|---|---|---|
| `TOTAL_WITHIN_LIMIT` | TotalWithinLimit | Blocking | `{}` (sum of items ≤ `total_limit`) |
| `VENUE_SHARE_MAX` | CategoryShareMax | Warning | `{"category":"Venue","maxPercent":50}` |
| `SINGLE_ITEM_MAX_SHARE` | ItemAmountMax | Warning | `{"maxPercentOfTotal":40}` |
| `CONTINGENCY_MIN` | ContingencyMin | Warning | `{"category":"Other","minPercent":5}` |

**Default approval policies:**

| name | applies_to | condition | required role | min_approvals | sort_order |
|---|---|---|---|---|---|
| High-value proposal | Proposal | `{"all":[{"field":"budget.total","op":"gt","value":1000000}]}` (LKR 1,000,000, in the event's budget currency) | EventApprover | 2 | 10 |
| Standard proposal | Proposal | `{}` | EventApprover | 1 | 100 |
| Manual event | ManualEvent | `{}` | EventApprover | 1 | 100 |

### 7.2 Demo seed (Development only)
It runs only when `ASPNETCORE_ENVIRONMENT=Development` **and** `--demo` (or `Seed:Demo=true`) is set, and it
refuses to run otherwise. All demo data is marked: emails use the reserved `.test` TLD, and slugs and SKUs start with `demo-`.

- **Users:** one per role: `attendee@eventflow.test`, `organizer@eventflow.test`, `venues@eventflow.test`,
  `resources@eventflow.test`, `approver@eventflow.test`, `admin@eventflow.test`, plus a **second approver**
  `approver2@eventflow.test` so the 2-approval High-value policy can be tested (R1), and two extra attendees
  `attendee2@eventflow.test` and `attendee3@eventflow.test` so the waitlist has real, distinct people on it. Each has a `user_profiles` row
  and confirmed email. Passwords come from configuration (`Seed:DemoUserPassword` via user-secrets) and are never
  in code. If the value is missing, the seeder stops with a clear error.
- **All amounts are in LKR** (Q1).
- **Venues (6):** different cities, capacities (40 to 2,000), rates and feature sets. One gets a future
  `venue_blocks` row (maintenance), so the block rules have something to show.
- **Equipment (30)** across the 8 categories: about 20 non-serialized items (chairs, cables, …) with
  `total_quantity`, and about 10 serialized items (projectors, microphones, …) with 2 to 5 `equipment_units` each.
- **Events (10)**, owned by the demo organizer, one per status:
  - `Draft`, `Submitted`, `PlanningFailed`, `ProposalReady`, `UnderReview`, `ChangesRequested`, `Approved`,
    `Scheduled`, `Published`, `Completed`.
  - Each has consistent `event_status_history`.
  - Events from `ProposalReady` onward get a minimal proposal with `payload.source = "demo-seed"`, which makes clear it isn't real AI output.
  - `Approved` and later events have matching reservations, allocations and budgets.
- **Registrations:**
  - The `Published` event has 2 ticket types (Standard, VIP), 5 registrations with tickets, and the full VIP ticket type has 2 waitlist entries.
  - The `Completed` event has 3 registrations, 2 of them checked in.

---

## 8. Migration plan

All migrations live in `EventFlow.Infrastructure/Persistence/Migrations`. They are applied by the **owner** role
over the **direct** (non-pooled) Neon endpoint, through a migration bundle or `dotnet ef database update` in
CI/CD. They are never run automatically when the app starts in production.

| # | Migration | Contents | Kind |
|---|---|---|---|
| 1 | `InitialSchema` | All 52 tables, PKs, FKs (with delete behaviour), unique and partial indexes, B-tree and BRIN indexes, all CHECK constraints (including enum CHECKs and `HOR`), `jsonb`/`tstzrange`/`inet`/`bytea` columns, the Identity schema with renamed tables. | EF-generated from the model |
| 2 | `ExtensionsExclusionsTriggers` | `CREATE EXTENSION btree_gist`; `ex_venue_reservations_no_overlap`; `ex_venue_blocks_no_overlap`; the GiST index `ix_resource_allocations_equipment_id_during`; `fn_venue_block_reservation_guard` and its 2 triggers; `fn_reject_modification` with the append-only triggers on `audit_logs` and the 7 Q12 tables; `fn_ai_proposals_immutable` and its trigger. Includes a full `Down()`. | Raw SQL (`migrationBuilder.Sql`) |

| 3 | `BudgetItemRemovalAndSource` (Phase 08) | `budget_items.removed_at`, `removed_by` (FK → users, CK both-or-neither, index) and `source_ref` with the filtered unique index `ux_budget_items_budget_id_source_ref`. Includes `Down()`. | EF-generated |

Why migration 3 was needed: Q4 revokes DELETE on `budget_items` from the app role, so an organizer removing a line
from a Draft budget cannot delete the row; a soft-removal column is the only way to keep the grant and still let a
line stop counting. `source_ref` lets an accepted suggestion update its own line instead of adding a duplicate, and
the unique index makes that safe under concurrent accepts. No existing row changes (all three columns are nullable).

| 4 | `OutboxIndexes` (Phase 09) | `ix_outbox_messages_processed_at (processed_at) WHERE processed_at IS NOT NULL` (EF) and the expression index `ix_outbox_messages_approval_reminder ((payload->>'approvalRequestId'), occurred_at) WHERE type = 'approval.reminder'` (raw SQL: EF cannot model expression indexes). Includes `Down()`. | EF-generated + raw SQL |

Why migration 4 was needed: the `ApprovalReminders` job finds the last reminder of each Pending request through
`payload->>'approvalRequestId'` (twice per request). EXPLAIN ANALYZE on a local PostgreSQL 17 with 200 000 outbox
rows showed a parallel sequential scan, about 15 ms per lookup; with the partial expression index it is an index
scan of about 0.05 ms, and the index stays small because only `approval.reminder` rows are in it. The
`processed_at` index lets `CleanupProcessedOutbox` delete the oldest processed rows in batches without a table
scan. Both are plain `CREATE INDEX` statements: on a large production table, consider building them with
`CONCURRENTLY` by hand before deploying (Phase 19). No data changes.

| # | Migration | Contents | Kind |
|---|---|---|---|
| 5 | `DeviceTokenSessions` (Phase 12) | `device_tokens`: `token_hash`, `session_id`, `revoked_at`; `token` becomes nullable; unique `(user_id, token_hash)` replaces the unique token; `Web` leaves the platform check. Includes `Down()` (which empties the table: phones register again). | EF-generated + 2 data statements |

Why migration 5 was needed: the table from migration 1 had no way to revoke a registration, to tie it to the login
session that made it, or to find a token without comparing the token itself. No table is added (still 52).

A generated idempotent script of every migration is committed at [docs/db/migrations.sql](db/migrations.sql) for reference.

**Not migrations:**
- `scripts/sql/create-app-role.sql`: run once per Neon branch by a human.
- `scripts/sql/grant-app-privileges.sql`: run after every `database update` (CI/CD step, or by hand).
- Reference and demo seed: the application seeder (§7).

Notes:
- The EF model doesn't know about migration 2's objects, so future `migrations add` diffs won't touch them.
  Integration tests check they exist (`pg_constraint`, `pg_trigger`, `pg_extension`).
- Integration tests run against a disposable PostgreSQL 17 container (Testcontainers; Docker is available locally
  and in CI) rather than Neon, so CI needs no database secret (Q18).
- **Test isolation (R4):** `audit_logs` and the Q12 tables cannot be truncated, so tests never clean up with
  `TRUNCATE`. Instead the migrations are applied once to a template database, and every test collection gets its
  own `CREATE DATABASE … TEMPLATE …` copy.
- Later phases add migrations only for their own changes (e.g. new enum values change a CHECK).

---

| # | Migration | Contents | Kind |
|---|---|---|---|
| 6 | `AiRunLifecycle` (Phase 13) | `ai_workflows`: `progress_step`, `progress_percent`, `attempt_count`, `dispatch_id`, `correlation_id` with two CHECKs; `AwaitingReview` joins the status CHECK. Includes `Down()` (fails while a row is `AwaitingReview`). | EF-generated |

Why migration 6 was needed: a run has to record how far it got, how often it was sent and which dispatch may still
report on it, and a finished run that waits for a person is not `Succeeded`. No table is added (still 52) and no
existing row changes. The indexes on active runs still cover only `Queued` and `Running`.

| # | Migration | Contents | Kind |
|---|---|---|---|
| 7 | `RunKind` (Phase 16) | `ai_workflows.kind` (varchar(32) NOT NULL, default `planning`, `ck_ai_workflows_kind`), backfilled in the same migration (`venue_search` for runs with a `venue_search` step row, everything else `planning`); `ux_ai_workflows_one_active_per_event_kind (event_id, kind)` replaces `ux_ai_workflows_one_active_per_event`. Includes `Down()` (cancels, never deletes, all but the newest active run of an event so the old index can return). | EF-generated plus raw SQL for the backfill |

Why migration 7 was needed: Phase 15 recognised a venue run by a step row, which made every list query join
`ai_workflow_steps` and left no room for a third kind. A real column is cheaper and checkable. The same change
relaxes "one active run per event" to "one active run per event and kind" so a venue run and a resource run can be
active together; a new run never cancels another kind. Expand-style: the column has a default, so code from before the
migration keeps inserting valid `planning` rows. No table is added (still 52); no row is deleted. The step row of a
venue run stays, because it holds the run's candidate snapshot. The app role needs no new grant (table-level grants
already cover the column); run `db-grant.ps1` after migrating as always.

| # | Migration | Contents | Kind |
|---|---|---|---|
| 8 | `BudgetCheckKind` (Phase 17) | Replaces `ck_ai_workflows_kind` so `budget_check` is allowed next to `planning`, `venue_search` and `resource_search`. Down cancels active budget runs, relabels `budget_check` rows to `planning` (history kept) and restores the three-kind CHECK. | Expand (CHECK only) |
| 9 | `ListIndexes` (Phase 18) | Three indexes found by EXPLAIN on a synthetic large database: `ix_audit_logs_occurred_at_id (occurred_at DESC, id DESC)`, `ix_events_starts_at_id (starts_at DESC, id) WHERE deleted_at IS NULL`, and a covering `ix_budget_items_live_amount (budget_id) INCLUDE (amount) WHERE removed_at IS NULL`. All `IF NOT EXISTS`; Down drops them. Audit page 52 ms to 0.09 ms, events list 23 ms to 0.13 ms at the synthetic size (docs/PERFORMANCE_REPORT.md; ADR 0010). | Expand (indexes only; on a large live table build them `CONCURRENTLY` by hand first) |
| 10 | `DataProtectionKeys` (Phase 19) | One table, `data_protection_keys` (identity id, friendly_name, xml), so ASP.NET data-protection keys survive restarts and redeploys (they protect e-mail confirmation and reset tokens). Not audited. 54 tables. | Expand (new table only) |

Why migration 8 was needed: a budget run is a run of its own kind and the CHECK is closed. No table or column is added
(still 52 tables). Run `neon-setup.ps1` after pulling. See [ADR 0009](adr/0009-ai-workflow-orchestration-and-budget-agent.md).

---

## 9. Open questions

Reviewed by the human after Part A. Each decision has been applied throughout this document.

| # | Question | Recommendation | Decision |
|---|---|---|---|
| Q1 | **Currency.** Which default/base currency? Can one event mix currencies (ticket prices vs budget)? | Configure a platform default (`system_settings: currency.default`, seeded as `USD` unless you name another). All money within one event, including its budget, uses that event's budget currency; the app enforces this. No FX conversion in v1. | **LKR** platform default (`system_settings` `currency.default` = `"LKR"`). One currency per event, app-enforced. No FX in v1. Demo seed uses LKR. |
| Q2 | **Draft events without dates.** The brief has `ends_at > starts_at`; I made both columns nullable until the event is `Approved` (§10 D1). | Accept. The AI planner picks the window from `event_requests.preferred_window`. | Accepted. |
| Q3 | **Phone duplication:** `users.phone_number` (Identity) vs `user_profiles.phone`. | Keep Identity's `phone_number` as the single source, and drop `user_profiles.phone` (or keep it only as a public contact number). | Keep `users.phone_number` only. `user_profiles.phone` **removed**. |
| Q4 | **App-role DELETE on never-delete tables.** The brief grants DELETE everywhere except `audit_logs`. | Also revoke `DELETE` on the never-delete tables: `event_budgets`, `budget_items`, `expenses`, `venue_reservations`, `resource_allocations`, `resource_movements`, `approval_requests`, `approval_decisions`, all `ai_*` tables, `event_status_history`, `check_ins`, `tickets`, `event_registrations`. Defence in depth at no cost. | Accepted. The grants script revokes DELETE on all listed tables. |
| Q5 | **Indexing `created_by`/`updated_by`.** "Index every FK" adds about 60 indexes that are rarely queried, and each slows writes. | Exempt these two columns from the rule (FKs kept, no index). Add an index later if an admin screen filters by author. | Accepted. No indexes on `created_by`/`updated_by`; FKs kept. |
| Q6 | **Equipment serial uniqueness:** global (as specified) or per equipment item? Different manufacturers can share serial numbers. | Use `UNIQUE (equipment_id, serial_number)`. | Accepted. `UNIQUE (equipment_id, serial_number)`. |
| Q7 | **Ticket codes in plaintext.** A database leak would expose valid ticket codes. | Keep plaintext in v1, because the attendee app must show the QR again and the QR payload is signed. Revisit in Phase 18 (option: store SHA-256 and derive the displayed code with an HMAC). | Accepted. Plaintext in v1; revisit in Phase 18. |
| Q8 | **VenueManager scope:** all venues, or only venues where `venues.manager_id` = the user? This also affects `checkin.perform_any`. | Scope to assigned venues (`manager_id`) when it is set; otherwise all venues. Check-in only for events reserved at their venues. | Accepted. |
| Q9 | **Organizer access to the catalogue.** The matrix gives organizers no `venues.read` or `equipment.read`, but manual events (`ManualEvent` policy) and reviewing proposals need venue and equipment details. | Grant `venues.read` and `equipment.read` to EventOrganizer. | Accepted. |
| Q10 | **Self-approval.** Does "cannot decide for own events" also bind SystemAdministrator, including overrides? Enforce in the DB too? | Yes, it binds everyone, overrides included. Enforce it in the application decision service with a test. A DB trigger is optional; I wouldn't add it in v1. | Accepted. |
| Q11 | **Seeding mechanism:** EF `HasData` (in migrations, needs fixed GUIDs) or an application seeder? | Use an application seeder that upserts by natural key (§7). It is easier to evolve, and the permission list will grow every phase. | Accepted. |
| Q12 | **More append-only guards.** Apply `fn_reject_modification` to `approval_decisions`, `event_status_history`, `check_ins`, `resource_movements`, `ai_tool_calls`, `ai_validation_results`, `ai_proposal_items` too? | Yes. It's cheap and catches bugs. Add it to migration 2. | Accepted. `fn_reject_modification` (UPDATE/DELETE/TRUNCATE) on the 7 listed tables. |
| Q13 | **`budget_items.amount` consistency and the locked-budget guard.** | Add `CHECK (amount = round(quantity * unit_cost, 2))`. Enforce "no item changes when the budget is locked" in the app for v1, with a trigger in Phase 08 if needed. | Accepted. `CHECK (amount = round(quantity * unit_cost, 2))` added. |
| Q14 | **Equipment availability algorithm:** the conservative sum of overlapping allocations vs the exact peak. | Phase 07 should implement the exact peak (a sweep over range boundaries in SQL); the conservative sum is a fallback. | Accepted. |
| Q15 | **Retention and PII.** `audit_logs`, `ai_tool_calls`, `notifications`, `outbox_messages` and `idempotency_keys` grow without bound, and tool-call arguments may contain PII. | Cleanup jobs for outbox (processed > 30 days), idempotency keys (expired) and notifications (read > 180 days). Partition `audit_logs` and `ai_tool_calls` by month in Phase 18 if volume needs it. Redact tool-call arguments before storing them. | Accepted. |
| Q16 | **Deleting user accounts (privacy requests).** Users are referenced by financial and audit data with RESTRICT. | Never hard-delete. Anonymise instead (scrub email, name, phone and profile; lock out; keep the id). Phase 03 or 18. | Accepted. |
| Q17 | **CLR timestamp type:** `DateTime` (UTC) or `DateTimeOffset`? | `DateTime` with `Kind=Utc` throughout, because Npgsql ranges use `NpgsqlRange<DateTime>`. A converter or interceptor rejects non-UTC values. | Accepted. |
| Q18 | **Test database:** Neon branches or local containers? | Testcontainers PostgreSQL 17 for integration tests (no secrets in CI). An optional Neon dev branch for manual testing, with credentials kept in user-secrets. | Accepted. |
| Q19 | **Enum CHECK `varchar(32)` vs `text`.** The brief says text. | `varchar(32)`, which behaves like `text` in PostgreSQL and bounds the size. A trivial change if you prefer `text`. | Accepted. |

---

## 10. Change log against the Phase 02 brief

### Columns added (➕)
| Table | Column(s) | Reason |
|---|---|---|
| roles | `description`, `is_system` | Admin UI text; protect the six seeded roles from rename or delete |
| event_requests | `currency` | Every money value needs a currency (`budget_limit`) |
| ticket_types | `currency` | Price needs a currency |
| venues | `currency`, `region`, `postal_code` | Rates need a currency; complete postal address |
| venue_reservations | `currency` | `price` needs a currency |
| equipment | `currency` | `daily_rate` needs a currency |
| resource_allocations | `hold_expires_at`, `confirmed_by`, `confirmed_at` | Same Held → Confirmed lifecycle as venues; the ResourceManager confirms (matrix) |
| event_budgets | `locked_by` | Accountability for locking a financial record |
| ai_workflow_steps | `error` | Diagnose failed steps |
| ai_proposals | `executed_by` | Execution is a privileged human action |
| ai_proposal_items | `cost_category` | Needed to turn a `Cost` item into a categorised `budget_items` row |
| approval_requests | `policy_id`, `required_role_id`, `min_approvals` | Traceability, and a snapshot of policy terms so later policy edits don't change open requests |
| contact_messages | `handled_by` | Accountability |

No tables were added beyond the 48 plus the 4 Identity support tables.

### Review findings applied in Part B
| # | Finding | Applied in |
|---|---|---|
| R1 | Demo seed adds `approver2@eventflow.test` so the 2-approval High-value policy is testable | §7.2 |
| R2 | Runtime uses `eventflow_app` over the pooled endpoint; migrations and seeding use the owner over the direct endpoint | §6 |
| R3 | No local psql: `scripts/db/*.ps1` wrappers run psql from the `postgres:17` Docker image | §6, NEON_SETUP.md |
| R4 | Tests isolate data with a fresh database per test collection (template copy), never `TRUNCATE` | §8 |

### Implementation notes (Part B)
| # | Note | Reason |
|---|---|---|
| I1 | Check violations (`23514`) map to **422** `validation`; foreign-key violations (`23503`) map to **422** `reference-not-found` | The request is well-formed but its content breaks a data rule. 23503 is not in the brief but would otherwise be a 500. |
| I2 | The database health check is a small custom `IHealthCheck` (`SELECT 1` with a 5 s timeout) instead of the EF/Npgsql health-check package | It reports `Unhealthy` without throwing when no connection string is configured, and its description never contains connection details. |
| I3 | Identity's schema is pinned to `IdentitySchemaVersions.Version2` (no passkey table) and the Identity entity classes live in Infrastructure | Keeps the 52-table design; the Domain project has no dependency on ASP.NET Core Identity. |
| I4 | `create-app-role.sql` reads the password with psql's `\getenv` | The wrappers pass secrets to Docker as `-e NAME`, so they never appear on a command line. |
| I5 | Seeding runs only through the `seed` command (no seeding at startup) | Same rule as migrations: nothing changes the database implicitly. |

### Deviations from the conventions
| # | Deviation | Reason |
|---|---|---|
| D1 | `events.starts_at` and `ends_at` are **nullable**, with `ck_events_dates` (both null, or `ends_at > starts_at`) and `ck_events_dates_required` (required from `Approved` on) | A draft or submitted event has no confirmed dates; the AI planner proposes them. Forcing placeholder dates would be fake data. |
| D2 | `user_claims.id` and `role_claims.id` are `integer` identity columns, not UUIDv7 | Fixed by ASP.NET Core Identity's `IdentityUserClaim<TKey>` and `IdentityRoleClaim<TKey>` (`int Id`). This also means the app role needs `USAGE` on sequences. |
| D3 | `audit_logs.entity_id` is `varchar(100)`, not `uuid` | Some audited entities have composite or natural keys (e.g. `system_settings.key`, `role_permissions`). |
| D4 | CASCADE also applies to `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`, `user_profiles`, `notification_preferences` and `device_tokens` (beyond the two examples) | These are all pure child rows with no meaning without their parent. In practice users are never hard-deleted. |
| D5 | Leaving the waitlist is a hard delete | The waitlist isn't financial, reservation, approval, AI or audit data, and keeping departed rows would complicate the partial unique index. The audit log keeps the trail. |
| D6 | Enum columns are `varchar(32)`, not `text` | See Q19. |
| D7 | `refresh_tokens`, `user_profiles` and `system_settings` have no `created_by`/`updated_by` (or only `updated_by`), but do have `xmin` | The owner is the user or key itself. They are concurrency-sensitive but not authored aggregates. |
| D8 | Append-only tables keep an `updated_at` column, which always equals `created_at` | Keeps "every table has created_at and updated_at" literally true. |
