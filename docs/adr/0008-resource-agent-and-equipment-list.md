# ADR 0008: Resource agent and the equipment list

- **Status:** Accepted
- **Date:** 2026-12-18
- **Phase:** 16

## Context
Phase 16 adds a third agent. Which equipment fits a need, and how much of it is free, are facts the backend can decide
exactly (Phase 07 already computes stock at the exact peak of overlapping allocations). A model can help only with the
soft part: which catalog item suits the need, a sensible quantity near the baseline, and a short reason. Item descriptions
are written by staff, so they are untrusted text. The proposal contract is frozen ([ADR 0004](0004-ai-api-contract-v1.md)).
Agents only propose; a human places holds and a resource manager confirms.

## Decision
1. **A closed catalog.** The model sees only the active catalog items that match a need (match strength 100/70/40 by
   key tokens), in the platform currency. It can pick among them; any other id fails intake.
1a. **Best tier only.** A need is filled, and the model is offered, only the candidates that match well (the need's words are
   all in the item's name or category, or the need is its category). A partial match (one word) is used only when nothing
   better exists, and otherwise stays an "also matched" alternative: a microphone stand does not stand in for a wireless
   microphone kit, even when the kit is out of stock. Found in the real-stack run, fixed in `ResourceRules.TopTier`.
2. **Backend baselines and a band.** Needs come from the organizer, else the newest alive planning proposal, else the
   planning request. The baseline quantity is the typed quantity, or attendees times a documented ratio
   (`AiService:ResourceRatios`). The model may suggest a quantity inside baseline ± `ResourceBandPercent` (25 %);
   outside it the backend clamps (warning `QUANTITY_CLAMPED`) and the ai-service rejects the answer so the model repairs it.
3. **The backend computes everything numeric.** Availability (exact peak, expired holds ignored), shortage, days, daily
   rate and line cost come from `EquipmentStock` and `EquipmentCost`. The model sends no cost; a cost in its answer is a
   blocking intake failure and no price is ever sent to it.
4. **Additive proposal section.** `ProposalV1.resourceProposal` (optional): lines of `{needKey, choices[{equipmentId,
   quantity, reason, caveats, substitutionNote}]}`. A failing proposal is kept `Invalid`; the list then falls back to
   rules. A resource proposal can never be accepted as a plan and is refused on a non-resource run (422).
5. **Run kinds are a column (migration 7).** `ai_workflows.kind` (`planning`, `venue_search`, `resource_search`) replaces
   the step-row convention. The one-active-run rule is now per (event, kind): a venue run, a resource run and a
   planning run can be active together, two of the same kind cannot, and a new run cancels only its own kind. The
   backfill reads the old venue step-row. Down cancels extra active runs (nothing is deleted).
6. **Rule-based fallback.** `GET /events/{id}/resource-proposal/` always works without AI.
7. **Per-line human actions.** `POST .../allocations` loops over `AllocationService.CreateAsync`, one transaction per
   line (all-or-nothing within a line, independent between lines). Outcomes: `held`, `shortage` (409
   `insufficient-stock`, including losing a race), `refused` (inactive, mismatching item, event not reservable). Items
   must be active and match the need. Nothing is confirmed: a resource manager confirms through the existing flow.
   "Dismiss" in the UI is browser-local only.
7. **No AI path can allocate.** The service identity gets 401/403 on every allocation endpoint (tested).

## Consequences
- Migration 7 must be applied to Neon (`neon-setup.ps1`).
- `AiAssistState` (renamed from `VenueAiState`; only an OpenAPI component name changed) is the AI state of both the venue and the resource list.
- Quantity ratios are coarse defaults; the organizer can type quantities.
