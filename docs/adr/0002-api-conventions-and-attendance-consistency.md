# ADR 0002: API conventions, ownership answers and attendance consistency

- **Status:** Accepted
- **Date:** 2026-12-12
- **Phase:** 05

## Context
Phase 05 adds the first feature endpoints (events, ticket types, registrations, waitlist, tickets and check-in).
Every later phase builds on the same conventions, and registrations and check-in are the first places where
concurrent requests compete for a scarce resource (seats, a single admission per ticket).

## Decision
1. **Shared conventions** (docs/API_DOCUMENTATION.md "Conventions"): UTC-only times (`Z` or `+00:00`, anything else
   is a 400), money as a two-decimal string next to a currency, enums by name, one paging envelope
   (`items, page, pageSize, totalCount, totalPages`; `pageSize` 1–100), allow-listed `sort=field[:asc|desc]`,
   domain errors as ProblemDetails `urn:eventflow:problems:<slug>`.
2. **Ownership answers 404, missing permission 403.** Endpoints that accept an own-scope or an any-scope permission
   use an any-of policy (403 when the caller holds neither); the service answers 404 for a record the caller may
   not see, the same as for one that does not exist. Other organizers cannot discover event, ticket or
   registration ids.
3. **Optimistic concurrency over HTTP**: the row's `xmin` is a strong ETag; edits require `If-Match` (428 without,
   412 when stale) and the save re-checks it.
4. **Idempotency keys** on POSTs that must not run twice (registration, waitlist), stored in `idempotency_keys` per
   user for 24 hours: replay on the same request, 422 on a different one, 409 while the first is running.
5. **One status changer.** `EventStatusChanger` is the only code that changes an event's status; it checks the
   transition table (Domain) and its guards and writes the history and audit rows in the same transaction.
   Only five transitions are exposed through the API now; the rest belong to the planning and approval phases.
6. **Seats and admissions are decided by the database**: conditional `UPDATE`s under a fixed lock order (event row,
   then ticket-type row), with unique indexes and check constraints as backstops. Waitlist promotion happens in the
   cancelling transaction.
7. **Signed QR payloads** (`1.<ticketId>.<eventId>.<HMAC-SHA256>`) with a separate key (`Qr:SigningKey`); the ticket
   code is in the signed message but never in the payload or any response. No server-side QR images.
8. **The OpenAPI document is committed** and the web app generates its types from it (openapi-typescript); a backend
   test and the frontend CI fail when either side is stale.
9. **Feature services live in Infrastructure** and use EF Core directly, as the Phase 03 auth services do; they throw
   `ProblemException` (Application) and the API maps it. Application stays free of persistence details.

## Consequences
- Clients handle one error shape and one paging shape; the generated types make contract drift a build failure.
- 404 for foreign records means an organizer cannot tell "not yours" from "does not exist"; support tooling must use
  the any-scope permissions.
- Retried registrations are safe, and overselling is impossible even under load (tested with 50 parallel requests
  for 10 seats, repeated).
- Rotating `Qr:SigningKey` invalidates every QR code shown so far; attendees fetch new ones.
- Putting services in Infrastructure is simpler than ports in Application, at the cost of testing them only with a
  real database (Testcontainers), which the concurrency guarantees need anyway.
