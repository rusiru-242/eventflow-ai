-- Grants the runtime role eventflow_app its data-access privileges. Run as the owner role after EVERY migration.
-- Idempotent. Usage: scripts/db/db-grant.ps1. See docs/DATABASE_DESIGN.md §6.2.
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
