# ADR 0010: Index strategy

Status: accepted (Phase 18)

## Context
Up to Phase 17 indexes were added where a query was known to need one (unique and foreign-key indexes, the public
listing partial index, the outbox indexes). Phase 18 measured the hot read paths on a throwaway copy of the database
grown to 200 000 events, 1 000 000 registrations, 1 000 000 audit rows, 500 000 notifications, 200 000 outbox rows,
50 000 budgets with 150 000 lines and 60 000 venue reservations (`scripts/perf/seed-large.sql`, procedure in
`docs/PERFORMANCE_REPORT.md`), with `EXPLAIN (ANALYZE)` on the SQL the API actually sends.

## Decision
1. **Index a query when `EXPLAIN ANALYZE` on realistic volume shows it scanning or sorting the table, not before.** The
   evidence goes into the migration's comment. No speculative indexes: every index costs writes and storage.
2. **Migration 9 (`ListIndexes`) adds three, all measured:**
   - `ix_audit_logs_occurred_at_id (occurred_at DESC, id DESC)`: newest-first audit page 52 ms → 0.09 ms (39 MB at 1 M rows).
   - `ix_events_starts_at_id (starts_at DESC, id) WHERE deleted_at IS NULL`: staff event list 23 ms → 0.13 ms (8 MB).
   - `ix_budget_items_live_amount (budget_id) INCLUDE (amount) WHERE removed_at IS NULL`: the sum of a budget's live lines
     becomes an index-only scan; the over-limit filter over 50 000 budgets 500 ms → 166 ms (6 MB).
3. **Already adequate, left alone** (measured): public listing (0.3 ms, partial index), registrations by event/user,
   notifications by user, outbox dispatcher, reservations (exclusion-constraint GiST), event search by text (78 ms at
   80 000 public events).
4. **Not added, with the trigger to revisit:** a trigram index (`pg_trgm`) for the public text search. It is linear in the
   number of published events (78 ms at 80 000) and needs an extension on Neon, so it waits until search p95 exceeds
   ~250 ms. A stored `planned_total` on budgets for the over-limit filter waits for the same kind of evidence (it needs
   trigger or application maintenance and a backfill).
5. **Migrations that build indexes** use `CREATE INDEX IF NOT EXISTS` so an operator can build them first with
   `CREATE INDEX CONCURRENTLY` (outside a transaction, same name) on a large live database and let the migration record
   itself. On the current data volumes a plain build takes milliseconds.
6. **`GET /budgets` pages in SQL** (it used to load and evaluate every budget in memory); only the
   `hasBlockingFailures` filter, which needs the rule engine, still evaluates candidates in memory.

## Consequences
- Writes to `audit_logs` (append-only, hot) pay one more index; measured insert cost was not significant at the volumes
  tested, but it is the index to drop first if write latency ever matters more than the audit screen.
- The exact `totalCount` of every paged list is a `count(*)`; at 1 M audit rows it is the largest remaining cost of that
  screen (a parallel scan). If audit grows well beyond that, switch that one screen to keyset paging with an estimated count.
