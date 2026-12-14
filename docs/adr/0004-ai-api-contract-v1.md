# ADR 0004: AI API contract v1

- **Status:** Accepted
- **Date:** 2026-12-13
- **Phase:** 10 (contract only; the AI service is wired in Phases 13–17)

## Context
The organizer portal built in Phase 10 needs an "AI planning" tab and a proposal page. The agents that will fill them
(requirements, venue, resource, budget and compliance agents in `ai-service/`) arrive in Phases 13–17. We want the
frontend, the mobile app and the AI service to code against a stable shape now, without:
- presenting fake proposals as working functionality (CLAUDE.md rule 7);
- letting an agent change anything by itself (rule 6: agents only propose, execution needs backend validation and
  human approval);
- giving the AI service database access (rule 3).

## Decision
1. **Planning requests are real now.** `POST /api/v1/events/{eventId}/planning-requests` (`planning.submit_own`,
   owner only, others get 404) stores a new, immutable version in `event_requests` (version = previous max + 1) and
   writes the audit entry `planning.request_saved`. It answers `201 { eventRequest, aiStatus: "not-enabled",
   workflowId: null }`. No `ai_workflows` row is created and the event status does not change. Requests are allowed
   only while the event is `Draft`, `ChangesRequested` or `PlanningFailed` (else 409 `invalid-state`). A budget limit
   must be in the platform currency (else 422 `currency-not-allowed`). `GET` on the same route lists the versions,
   newest first.
2. **Everything else answers 501.** `GET /ai/workflows/{id}`, `GET /ai/workflows/{id}/steps`, `GET /proposals/{id}`,
   `GET /proposals/{id}/validation` and `POST /proposals/{id}/execute` exist with their final permissions
   (`proposals.read_own|read_any`, `proposals.execute_own|execute_any`) and answer **501** ProblemDetails
   `urn:eventflow:problems:ai-not-enabled`. Clients show an honest "not enabled yet" state. Execute already requires
   an `Idempotency-Key` and a body `{ proposalVersion }`.
3. **ProposalV1 is frozen** (`schemaVersion: "1.0"`, `EventFlow.Infrastructure/Ai/AiContract.cs`):
   `requirements` (RequirementsSummary), ranked `venueOptions` (venue id, window, fit reasons, conflicts, price
   estimate), `resourcePlan` (equipment id, quantity, window, alternatives, shortage), `costEstimate` (lines by budget
   category, total, currency; money as 2-decimal strings), `risks`, `requiredApprovals`, `complianceFlags`. A test
   (`AiContractTests`) pins the property names of every contract schema in `openapi/v1.json`.
4. **Execution goes through the manual path.** From Phase 13, executing an approved proposal version runs the same
   validated commands an organizer runs by hand (reservations, allocations, budget, submit for approval) inside the
   same transactions and lock order. A proposal never bypasses `EventPreconditions`, `ApprovalService` or audit.
5. **Changing the contract** (renaming, removing or retyping a field) needs a new ADR and a new `schemaVersion`.
   Adding optional fields is allowed with an update to the frozen-shape test.

## Consequences
- The portal can ship the AI planning tab now with real stored requests and a truthful disabled proposal view.
- Phase 13 replaces the 501 handlers and sets `aiStatus: "queued"` with a `workflowId`; clients need no shape change.
- Phase 13 note: planning requests now queue runs and `/ai/workflows/*` returns them. The status enum gained
  `AwaitingReview` (additive). `/proposals/*` still answers 501; execution (decision 4) arrives in Phases 14–17.
- The frozen-shape test fails on any accidental contract change, which forces this ADR to be revisited.
