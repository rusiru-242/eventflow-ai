-- Bulk synthetic data for the Phase 18 performance review. Run ONLY against a throwaway copy of the demo database
-- (never Neon, never a database anyone uses): see docs/PERFORMANCE_REPORT.md for the exact procedure.
-- Sizes (change the numbers to scale): 20 000 users, 200 000 events, 1 000 000 registrations, 1 000 000 audit rows,
-- 500 000 notifications, 200 000 outbox rows, 3 000 venues with 60 000 reservations, 50 000 budgets with 150 000 lines.
\set ON_ERROR_STOP on
\timing on
BEGIN;
SET LOCAL synchronous_commit = off;

INSERT INTO users (id, user_name, normalized_user_name, email, normalized_email, email_confirmed, security_stamp, concurrency_stamp, lockout_enabled)
SELECT gen_random_uuid(), 'perf' || n || '@perf.test', upper('perf' || n || '@perf.test'), 'perf' || n || '@perf.test',
       upper('perf' || n || '@perf.test'), true, md5(n::text), md5(n::text), true
FROM generate_series(1, 20000) n;

CREATE TEMP TABLE perf_users AS SELECT id, row_number() OVER () AS un FROM users WHERE email LIKE 'perf%@perf.test';
CREATE UNIQUE INDEX ON perf_users (un);
CREATE TEMP TABLE perf_cat AS SELECT id, row_number() OVER (ORDER BY id) AS cn FROM event_categories;

-- Events: 40% Published (public), 20% Draft, rest spread over other statuses; start dates spread over -2 .. +2 years.
INSERT INTO events (id, organizer_id, category_id, title, slug, description, status, starts_at, ends_at, time_zone,
                    expected_attendance, visibility, published_at, cancelled_at, cancellation_reason)
SELECT gen_random_uuid(), u.id, c.id, 'Perf event ' || n, 'perf-event-' || n, 'Synthetic event number ' || n,
       s.status, s.starts, s.starts + interval '4 hours', 'Asia/Colombo', 50 + (n % 500),
       CASE WHEN s.status = 'Published' AND n % 5 <> 0 THEN 'Public' ELSE 'Private' END,
       CASE WHEN s.status = 'Published' THEN s.starts - interval '30 days' END,
       CASE WHEN s.status = 'Cancelled' THEN now() END, CASE WHEN s.status = 'Cancelled' THEN 'perf' END
FROM generate_series(1, 200000) n
JOIN perf_users u ON u.un = 1 + (n % 20000)
JOIN perf_cat c ON c.cn = 1 + (n % (SELECT count(*) FROM perf_cat))
CROSS JOIN LATERAL (SELECT
    CASE WHEN n % 10 < 4 THEN 'Published' WHEN n % 10 < 6 THEN 'Draft' WHEN n % 10 = 6 THEN 'Completed'
         WHEN n % 10 = 7 THEN 'UnderReview' WHEN n % 10 = 8 THEN 'Scheduled' ELSE 'Cancelled' END AS status,
    now() + ((n % 1460) - 730) * interval '1 day' + (n % 12) * interval '1 hour' AS starts) s
;

INSERT INTO ticket_types (id, event_id, name, price, currency, capacity, sold)
SELECT gen_random_uuid(), e.id, 'General', 1500.00, 'LKR', 400, 0 FROM events e WHERE e.slug LIKE 'perf-event-%';

-- 1 000 000 registrations: 5 per event on the first 200 000 (event, user) pairs, unique per event.
INSERT INTO event_registrations (id, event_id, user_id, ticket_type_id, status, registered_at)
SELECT gen_random_uuid(), e.id, u.id, t.id, 'Registered', now() - (k * interval '1 hour')
FROM (SELECT id, row_number() OVER (ORDER BY slug) AS rn FROM events WHERE slug LIKE 'perf-event-%') e
CROSS JOIN generate_series(0, 4) k
JOIN perf_users u ON u.un = 1 + ((e.rn * 7 + k * 3001) % 20000)
JOIN ticket_types t ON t.event_id = e.id
ON CONFLICT DO NOTHING;
UPDATE ticket_types t SET sold = c.n FROM (SELECT ticket_type_id, count(*) n FROM event_registrations GROUP BY 1) c WHERE c.ticket_type_id = t.id;

INSERT INTO audit_logs (id, occurred_at, actor_id, actor_type, action, entity_type, entity_id, changes, correlation_id)
SELECT gen_random_uuid(), now() - (n * interval '20 seconds'), u.id, 'User',
       (ARRAY['event.updated','event.status_changed','registration.created','budget.item_added','auth.login'])[1 + n % 5],
       (ARRAY['Event','Registration','Budget','User','Event'])[1 + n % 5], 'ent-' || (n % 50000), jsonb_build_object('n', n), 'corr-' || n
FROM generate_series(1, 1000000) n JOIN perf_users u ON u.un = 1 + (n % 20000);

INSERT INTO notifications (id, user_id, type, title, body, read_at, created_at)
SELECT gen_random_uuid(), u.id, 'event.published', 'Perf notification ' || n, 'Body ' || n,
       CASE WHEN n % 3 = 0 THEN now() END, now() - (n * interval '30 seconds')
FROM generate_series(1, 500000) n JOIN perf_users u ON u.un = 1 + (n % 20000);

INSERT INTO outbox_messages (id, type, payload, occurred_at, processed_at, next_attempt_at)
SELECT gen_random_uuid(), 'event.published', jsonb_build_object('eventId', gen_random_uuid()), now() - (n * interval '10 seconds'),
       CASE WHEN n > 50 THEN now() - (n * interval '9 seconds') END, now() - (n * interval '10 seconds')
FROM generate_series(1, 200000) n;

-- Budgets (50 000) with 3 lines each.
INSERT INTO event_budgets (id, event_id, currency, total_limit, status)
SELECT gen_random_uuid(), e.id, 'LKR', 100000 + (rn % 900) * 1000, 'Draft'
FROM (SELECT id, row_number() OVER (ORDER BY slug) rn FROM events WHERE slug LIKE 'perf-event-%') e WHERE rn <= 50000;
INSERT INTO budget_items (id, budget_id, category, description, quantity, unit_cost, amount)
SELECT gen_random_uuid(), b.id, (ARRAY['Marketing','Catering','Staffing'])[k], 'Line ' || k, 1, 30000 + k * 1000, 30000 + k * 1000
FROM event_budgets b CROSS JOIN generate_series(1, 3) k WHERE b.event_id IN (SELECT id FROM events WHERE slug LIKE 'perf-event-%');

-- Venues and reservations: one venue per ~20 reservations, non-overlapping inside a venue (exclusion constraint).
INSERT INTO venues (id, name, slug, address_line1, city, country, capacity, hourly_rate, daily_rate, currency, time_zone, is_active)
SELECT gen_random_uuid(), 'Perf venue ' || n, 'perf-venue-' || n, '1 Perf Road', (ARRAY['Colombo','Kandy','Galle'])[1 + n % 3], 'LK',
       50 + n % 500, 10000, 80000, 'LKR', 'Asia/Colombo', true
FROM generate_series(1, 3000) n;
INSERT INTO venue_reservations (id, venue_id, event_id, during, status, price, currency, confirmed_by, confirmed_at)
SELECT gen_random_uuid(), v.id, e.id,
       tstzrange(date_trunc('day', now()) + (k * interval '1 day') + interval '9 hours', date_trunc('day', now()) + (k * interval '1 day') + interval '17 hours'),
       'Confirmed', 80000, 'LKR', (SELECT id FROM perf_users WHERE un = 1), now()
FROM (SELECT id, row_number() OVER (ORDER BY slug) rn FROM venues WHERE slug LIKE 'perf-venue-%') v
CROSS JOIN generate_series(0, 19) k
JOIN (SELECT id, row_number() OVER (ORDER BY slug) rn FROM events WHERE slug LIKE 'perf-event-%') e ON e.rn = v.rn * 20 + k - 19 + 100000;
COMMIT;
ANALYZE;
SELECT 'users' t, count(*) FROM users UNION ALL SELECT 'events', count(*) FROM events UNION ALL SELECT 'registrations', count(*) FROM event_registrations
UNION ALL SELECT 'audit_logs', count(*) FROM audit_logs UNION ALL SELECT 'notifications', count(*) FROM notifications
UNION ALL SELECT 'outbox', count(*) FROM outbox_messages UNION ALL SELECT 'budgets', count(*) FROM event_budgets
UNION ALL SELECT 'budget_items', count(*) FROM budget_items UNION ALL SELECT 'venue_reservations', count(*) FROM venue_reservations;
