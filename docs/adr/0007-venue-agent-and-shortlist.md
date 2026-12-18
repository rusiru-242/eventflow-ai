# ADR 0007: Venue agent and the venue shortlist

- **Status:** Accepted
- **Date:** 2026-12-18
- **Phase:** 15

## Context
Phase 15 adds a second agent. Choosing a venue has hard rules (capacity, availability, currency, budget) that the
backend can decide exactly, and a soft part (does this hall suit this event?) where a model can help. Venue
descriptions are written by venue managers, so they are untrusted text, like event text. The proposal contract is
frozen ([ADR 0004](0004-ai-api-contract-v1.md)): additions must be optional. Holding a venue already has a safe, tested
path (Phase 06). Agents only propose.

## Decision
1. **The backend decides who is eligible and in what order; the model only adds a bounded opinion.**
   `VenueCandidateService` applies hard filters: venue active and not deleted; free for the window by the existing
   availability definition (Confirmed, active Held and Blocks, via `VenueAvailabilityService.FreeVenues`, no new SQL
   semantics); platform currency; capacity at least the attendees and at most `max(attendees × 10, attendees + 100)`
   (`AiService:MaxCapacityFactor`); price within the budget share (default 50 % of the event budget, else of the planning
   request's limit) when a budget exists. Optional setup and teardown minutes widen the window. Counts of venues left
   out, by reason, are returned so an empty list can be explained.
2. **Scoring is a pure function** (`VenueScoring`): capacity 0–40, price 0–30, features 0–30 (20 required, 10
   preferred), total 0–100, rounded half away from zero. Ties break by price, capacity, name (ordinal, ignore case),
   then id. At most `AiService:MaxVenueCandidates` (10) candidates.
3. **Model influence is capped.** The final score is `0.8 × deterministic + 0.2 × (softFit / 5 × 100)`; a missing soft
   fit counts as neutral (2.5). The model can move a venue by at most 20 points of 100 and cannot rescue a venue the
   filters removed.
4. **No new tables, no migration.** A venue run is an ordinary `ai_workflows` row. Its kind and its closed candidate set
   live in one `ai_workflow_steps` row (`step_key = venue_search`, `agent = venue`, `summary` = the snapshot). A venue
   run needs an event request (`event_request_id` is NOT NULL): the latest one is reused or a minimal version 1 is made.
   One active run per event stays: a venue run never cancels a planning run and is refused (409) while one is active.
5. **Additive proposal section.** `ProposalV1.venueShortlist` (optional): the service sends `scores[{venueId, softFit,
   reason, caveats}]` and an optional note. Intake rules (blocking unless noted): shortlist present; no model cost
   (venue options, cost lines, estimated cost must be empty/zero); entry count; ids in the run's candidate set; no
   duplicates; soft fit 0–5; text limits (reason ≤ 300, ≤ 5 caveats ≤ 200 each, note ≤ 300); no links, e-mail
   addresses or markup; venues still active; venues still free (re-checked now). Warning: some candidates not scored.
   Info: candidates dropped because they are no longer free. A failing proposal is kept as `Invalid` with reasons; the
   shortlist shown is then the rule-based one. Entries are rebuilt from the snapshot and the live venue (name, capacity,
   features, price), never from the model.
6. **Rule-based fallback.** `GET /events/{id}/venue-shortlist` always works without AI (`provenance: rule_based`). With
   a validated AI proposal it answers `ai_assisted` (availability re-checked, `stale` when something changed). Otherwise
   the rule-based list comes with the AI state (`not_enabled`, `queued`, `running`, `rejected`, `failed`) and the reason.
7. **Holding is the existing flow.** "Place hold" is `POST /events/{id}/reservations` with an Idempotency-Key behind a
   confirmation dialog. The hold race is settled by the existing locks and constraints: one winner, the other a clean
   409. No AI path can hold, confirm or release; the service identity gets 401 on that endpoint. Accept and reject of
   plans refuse venue proposals (409). "Dismiss" is per browser (localStorage): persisting it server-side would need a
   table and a migration, which this phase avoided.
8. **Agent design.** `ai-service/app/agents/venue.py`: one batched, tool-less call with the scrubbed event summary,
   criteria and candidates as delimited data (descriptions truncated and scrubbed), repair retries when ids are
   unknown, duplicated or missing, a per-agent daily budget (`AI_AGENT_DAILY_BUDGET_VENUE`) and the shared concurrency
   limit. A separate LangGraph runs collect → score → validate → submit. The model is never shown prices or the
   deterministic score. The Fake model gives scripted scores; CI never calls Google.
9. **Notifications** come from the outbox: `ai.venue_shortlist_ready` (organizer) and `ai.proposal_invalid` with
   `kind: venue_search`, linking to the Find venue tab.

## Consequences
- A hostile venue description can at worst bend a reason sentence within 20 points of one venue's score; ids, prices,
  availability and costs are the backend's, and nothing is reserved without the organizer.
- Because kind lives in a step row, list queries join `ai_workflow_steps`; if later phases add more kinds, a real
  `kind` column (a migration) would be cleaner.
- The score weights are code constants, documented here, and covered by determinism tests.
