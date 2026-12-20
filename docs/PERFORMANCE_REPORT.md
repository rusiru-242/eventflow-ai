# Performance report (Phase 18)

What was measured, how, what was changed because of it, and what was **not** measured. Numbers are from one development
laptop (Intel i5-11400H, 12 logical cores, 16 GB, Windows 11) running the API, PostgreSQL 17 (Docker) and the load
generator **on the same machine**, so absolute values are pessimistic for the database and optimistic for the network.
They are for comparing before and after, not for capacity planning. Nothing here was run against Neon.

## 1. Method

| Piece | Where |
|---|---|
| Dataset | `scripts/perf/seed-large.sql`, run on a *copy* of the demo database (`CREATE DATABASE … TEMPLATE …`) inside a throwaway Postgres container. 20 000 users, 200 000 events (40 % published), 200 000 ticket types, 1 000 009 registrations, 1 000 890 audit rows, 500 076 notifications, 200 090 outbox rows, 50 011 budgets with 150 041 lines, 3 000 venues with 60 009 reservations. |
| API | Release build started by `scripts/perf/api-up.sh` (Development environment, log level Warning so log I/O does not skew timings, rate limits raised so the limiter is not what is measured). |
| Load | `scripts/perf/load-test.mjs`: dependency-free Node script, N workers, equal-weight rotation over 12 requests, p50/p95/p99 per request. 10 s warm-up discarded. |
| Plans | `EXPLAIN (ANALYZE)` in `psql` on the SQL the API sends (captured with `log_min_duration_statement`). |

The mix gives every request the same count, so heavy admin screens are over-represented compared with real traffic
(where "unread count" and "me" dominate). Read each row on its own.

## 2. Findings and what changed

| # | Finding (evidence) | Change | Result |
|---|---|---|---|
| P1 | `GET /budgets` loaded **every** budget and every line, ran the rule engine in memory, then paged. | Page in SQL (count + one page); over-limit filter as a SQL sum; only `hasBlockingFailures` still evaluates in memory. Test `BudgetListFilterTests`. | O(page) instead of O(budgets) for the normal case. |
| P2 | Audit screen: parallel seq scan + top-N sort of 1 M rows, **52 ms**. | Migration 9, `ix_audit_logs_occurred_at_id (occurred_at DESC, id DESC)`. | **0.09 ms** (index scan, 50 rows). |
| P3 | Staff event list: seq scan + sort of 200 k events, **23 ms**. | `ix_events_starts_at_id`. | **0.13 ms**. |
| P4 | Over-limit filter: correlated sum per budget, **500 ms** at 50 k budgets (bitmap heap scan per budget, JIT 169 ms). | `ix_budget_items_live_amount` (covering, partial) → index-only scans. | **166 ms**. |
| P5 | PostgreSQL JIT compilation added 60–170 ms to the heavy queries. | Recommendation, not code: `ALTER DATABASE … SET jit = off` (or the role). Measured below. | −20 to −30 % on the heavy requests. |

Already fine (measured, left alone): public listing (**0.3 ms**, partial index), my events, notifications, unread count,
registrations by user, outbox dispatcher, reservations (GiST exclusion constraint). Public text search is a sequential
filter over published events: **78 ms** at 80 000 public events, linear; trigger for a trigram index is in ADR 0010.

### Plans (excerpts)

```
audit_logs ORDER BY occurred_at DESC, id DESC LIMIT 50
  before: Gather Merge → Sort (top-N heapsort) → Parallel Seq Scan on audit_logs    Execution Time: 52.272 ms
  after : Index Scan using ix_audit_logs_occurred_at_id                             Execution Time: 0.094 ms

budgets over limit (page of 20)
  before: Seq Scan event_budgets → Bitmap Heap Scan budget_items ×50 011            Execution Time: 499.661 ms (JIT 168.9 ms)
  after : Seq Scan event_budgets → Index Only Scan ix_budget_items_live_amount ×50 011   Execution Time: 166.078 ms
```

## 3. Load test (HTTP, whole mix, same machine)

Equal-weight rotation, milliseconds. "baseline" = before the Phase 18 changes (JIT on); "final" = indexes + JIT off.

### 20 concurrent workers, 30 s

| request | baseline p50 | baseline p95 | baseline p99 | final p50 | final p95 | final p99 |
|---|---:|---:|---:|---:|---:|---:|
| public events list | 45 | 89 | 156 | 48 | 97 | 115 |
| public events search | 48 | 78 | 135 | 50 | 89 | 117 |
| my events (organizer) | 16 | 41 | 79 | 17 | 41 | 57 |
| events list (staff) | 388 | 801 | 1002 | **79** | 126 | 155 |
| budgets list (staff) | 792 | 1210 | 1365 | 613 | 924 | 1124 |
| budgets over limit | 4111 | 5034 | 5481 | **1489** | 1916 | 2005 |
| audit log page | 1628 | 3478 | 3961 | **367** | 655 | 712 |
| notifications | 13 | 41 | 103 | 14 | 37 | 55 |
| unread count | 7 | 27 | 102 | 8 | 21 | 35 |
| my registrations | 18 | 51 | 110 | 16 | 39 | 54 |
| me | 27 | 71 | 108 | 27 | 70 | 96 |
| **throughput (whole mix)** | **28 req/s** | | | **77 req/s** | | |

Zero non-200 responses in every run.

### 100 concurrent workers, 30 s (overload: more workers than cores)

| request | baseline p50 | baseline p99 | final p50 | final p99 |
|---|---:|---:|---:|---:|
| public events list | 2203 | 4311 | 837 | 1530 |
| my events | 1098 | 2474 | 404 | 796 |
| events list (staff) | 2524 | 4393 | 710 | 1281 |
| budgets over limit | 9993 | 12666 | 3563 | 4546 |
| audit log page | 10329 | 13795 | 2813 | 3955 |
| notifications | 1129 | 2514 | 409 | 820 |
| unread count | 527 | 1482 | 205 | 403 |
| **throughput** | **28 req/s** | | **83 req/s** | |

No errors and no 5xx at 100 workers: the API degrades by queueing, not by failing. Those latencies are the machine's CPU
being shared between the load generator, the API and Postgres; do not read them as a service-level figure.

### JIT experiment (20 workers, before the indexes)

`ALTER DATABASE … SET jit = off`: budgets over limit p50 4111 → 2839 ms, budgets list 792 → 673, events list 388 → 341,
audit 1628 → 1610. Whole-mix throughput 28.2 → 35.5 req/s.

### What is still slow, and why

- **Audit page 367 ms (p50, 20 workers)**: the page itself is 0.09 ms; the rest is the exact `totalCount`, a
  `count(*)` over 1 M rows. Options if audit keeps growing: keyset paging with an estimated count for that one screen.
- **Budgets list / over limit** (613 / 1489 ms at 20 workers): per-budget evaluation of the rule engine for a page plus a
  count over a join. Fine for an admin screen at 50 k budgets; the stored-total option is in ADR 0010.

## 4. Concurrency and correctness under load

These run in every integration pass (so five times in the repeatability run), against real PostgreSQL:

| Scenario | Test | Asserts |
|---|---|---|
| Double booking | `VenueConcurrencyTests` (parallel holds for one slot: 2 and 20 at once, 10 rounds each; hold vs block) | exactly one reservation, every loser a 409 `venue-conflict` |
| Registration capacity | `ConcurrencyTests.Fifty_parallel_registrations_for_ten_seats_sell_exactly_ten_every_time` | exactly 10 registrations and tickets, 40 clean refusals, `sold` equals the count |
| Duplicate registration | `Parallel_duplicate_registrations_by_one_user_create_one` | one |
| Waitlist | `Parallel_waitlist_joins_get_unique_consecutive_positions`, `Parallel_cancellations_promote_each_waiting_user_exactly_once` | unique positions, each waiter promoted once, one outbox message each |
| Equipment | `AllocationConcurrencyTests`, `DeadlockDetectorTests` | no oversubscription; no deadlock under the global lock order |
| Approvals | `ApprovalConcurrencyTests` | one decision wins |
| Budget fix | `Two_applies_of_the_same_fix_at_once_change_the_budget_once` | one applied, the other 409 `stale-fix` (this test found a real race in Phase 18; see ADR 0009) |

## 5. SignalR

`scripts/perf/signalr-fanout.mjs`: 1 000 simultaneous WebSocket connections of one user opened in **0.8 s** against the
perf API, client heap 22 MB. **Delivery latency was not timed**: none of the cheap triggers produces a notification for a
listener (a registration writes no outbox message), and the real-API Playwright spec that proves a live notification
reaches the open page (`real-api-ai.spec.ts`, "retry … notified live") asserts delivery, not time. The hub connection
rate limit (60 / min / IP) is a deliberate cap; the script raises it. Server memory per connection was not measured.

## 6. Web app

Bundle: no JS chunk over 500 kB (largest: `charts` 406 kB raw / 113 kB gzip, loaded only by dashboard pages); 117 JS files,
1 668 kB raw in total. The **public home page** transfers 336 kB (267 kB JS, 14 kB CSS, one 47 kB font).

Lighthouse 12.8 against the production build (`vite preview`) with the real API, Chromium from Playwright:

| Page | Performance (mobile, simulated slow 4G) | Accessibility | Best practices | SEO |
|---|---:|---:|---:|---:|
| `/` | 54–84 (three runs: 54, 84, 58) | 100 | 93 | 100 |
| `/events` | 82 | 100 | 93 | 100 |
| `/events/demo-published-music-evening` | 81 | 100 | 93 | 100 |
| `/sign-in` | 87 | 100 | 93 | 100 |
| `/` (desktop preset) | **99** (FCP 0.65 s, LCP 0.74 s, TBT 0 ms) | | | |

Mobile performance on this machine is **noisy** (home: TBT 95 ms in one run, 1 862 ms in another, with the same build;
the extra time is "unattributable" main-thread work while the laptop runs Docker and the stack), so the mobile
performance figure is a range, not a result. Mobile first paint is 3.1 s under Lighthouse's simulated slow 4G and 4× CPU.

Findings, not changed in Phase 18:
- Every page loads the `forms` (zod, react-hook-form, 40 kB gz) and `radix` (41 kB gz) chunks because `api-client` parses
  token responses with zod and the layout uses Radix menus. Lighthouse estimates 138 kB of unused JS on the home page.
  Removing zod from the entry path is a refactor with risk to the auth flow; deferred.
- `theme-init.js` and the CSS are render-blocking (≈300 ms simulated). `theme-init.js` is deliberately synchronous (it
  prevents a flash of the wrong theme) and the CSP forbids inline scripts.
- Best practices 93: one console error on a first visit, the silent `POST /auth/refresh` answering 401 for a visitor
  without a session. Skipping the probe needs a client-side "had a session" hint; the trade-off (stale hint, tests that
  assume the probe) was judged not worth it this late.

## 7. AI service

Measured offline (Fake model, fake backend), `tests/test_capacity.py`:
- The concurrency cap (`max_concurrent_runs`, default 4) refuses the next run with `Busy` (HTTP 503), never queues.
- `close()` with four runs blocked in a 30 s model call cancels them in under 2 s and leaves no tasks.
- 400 runs after a warm-up retain under 3 MiB of Python allocations (`tracemalloc`); the remembered dispatch ids are
  bounded. In-process, one run with the Fake model costs about 45 ms, so model latency, not the service, dominates a real run.
Not measured: real Gemini latency or token counts (no live calls were made in Phase 18), memory of the real model client.

## 8. Mobile

Cold-start time and scroll jank need a device or emulator with a profiler. **Not measured in Phase 18** (no device; the
emulator in this environment is not a basis for a figure). The manual checklist item is in `docs/QA_MANUAL_CHECKLIST.md`.

## 9. Neon notes (nothing here was run on Neon)

- Run `ALTER DATABASE … SET jit = off` (or set it on the application role); the measurements above show 20–30 % on heavy reads.
- Use the **direct** endpoint for migrations (as `docs/NEON_SETUP.md` says). The pooled endpoint is PgBouncer in
  transaction mode: advisory locks, `SET`, and session state do not survive between statements. The API takes
  `pg_advisory_xact_lock` inside transactions (safe), but leader election for recurring jobs uses advisory locks and must
  use the direct endpoint or it will elect a leader per transaction. Check this before pointing the API at the pooler.
- Autosuspend means the first request after idle pays a cold start (hundreds of ms to seconds); keep the health probe
  interval below the suspend delay if that matters.
- Index build on a populated Neon table: build with `CREATE INDEX CONCURRENTLY` first (see ADR 0010).

## 10. Reproduce

```
# throwaway Postgres only
createdb … ; psql -f docs/db/migrations.sql; dotnet run --project backend/src/EventFlow.Api -- seed --demo
CREATE DATABASE eventflow_perf TEMPLATE eventflow;  psql -d eventflow_perf -f scripts/perf/seed-large.sql
PG_PASSWORD=… PG_PORT=… RUN_DIR=… scripts/perf/api-up.sh
REAL_API_PASSWORD=… node scripts/perf/load-test.mjs --base http://localhost:5091 --concurrency 20 --seconds 30
```
