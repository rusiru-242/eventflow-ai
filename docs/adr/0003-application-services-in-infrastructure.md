# ADR 0003: Feature services live in Infrastructure, next to the DbContext

- **Status:** Accepted
- **Date:** 2026-12-12
- **Phase:** 06 (records a decision made in Phases 03 and 05)

## Context
ADR 0001 describes `EventFlow.Application` as "use cases and ports". A strict reading would put every feature service
(events, registrations, venues, reservations) in Application, behind repository or query interfaces that
Infrastructure implements.

In practice the features of this system are dominated by database behaviour that an abstraction would hide or
duplicate:
- conditional `UPDATE`s that claim a seat or flip a ticket (`WHERE sold < capacity`, `WHERE status = 'Valid'`);
- row locks in a fixed order (`FOR SHARE` / `FOR UPDATE`), advisory locks and `FOR UPDATE SKIP LOCKED`;
- exclusion constraints and triggers whose errors (`23P01`, `EF001`, `EF002`) are part of the contract;
- explicit transactions inside the retrying execution strategy (`InTransactionAsync`);
- EF Core projections that must be translated to SQL (paging, sorting, filters).

Phase 03 (auth) and Phase 05 (events, attendance, tickets) already put their services in Infrastructure, and ADR 0002
item 9 recorded that in passing. Phase 06 adds venues, reservations and background jobs on the same pattern, so the
decision deserves its own record.

## Decision
1. **Domain** holds entities, value objects and pure rules: invariants, the event state machine, edit rules, slug
   generation, venue pricing, time-window rules. It references nothing and is unit-tested without a database.
2. **Application** holds what every layer shares and that has no persistence detail: permission names and claims,
   `ProblemException` (problem types), paging and sort contracts, ports such as `ICurrentUserAccessor`,
   `IAccountEmailSender` and `IDatabaseErrorClassifier`.
3. **Infrastructure** holds the feature services (`EventService`, `RegistrationService`, `CheckInService`,
   `VenueService`, `ReservationService`, …), the access helpers (`EventAccess`, `VenueAccess`), the status changers
   and the background jobs. They use `EventFlowDbContext` directly, call Domain for rules and throw
   `ProblemException` for domain errors.
4. **Api** endpoints stay thin: bind and validate the request, call one service method, map the result to HTTP
   (status code, ETag, Location). They contain no business rules and no queries.
5. Services return DTO records defined next to them (`EventModels`, `AttendanceModels`, `VenueModels`); the API's
   request contracts and validators stay in `Api/Endpoints/Contracts`.

## Consequences
- **Pro:** one place per feature, no pass-through interfaces, and the SQL that guarantees correctness is visible
  next to the rule it enforces.
- **Pro:** the dependency rules from ADR 0001 still hold (`ArchitectureTests`): Application and Domain do not
  reference EF Core, and the Api does not touch the DbContext from endpoints.
- **Con:** feature services can only be tested against a real database. We accept this: their guarantees
  (no overselling, no overlapping reservations, exactly-once job work) can only be proven there, with Testcontainers.
  Pure rules are pulled into Domain so they stay unit-testable.
- **Con:** swapping the ORM or the database would touch every service. That is not a goal; PostgreSQL features
  (exclusion constraints, advisory locks) are part of the design.
- **Con:** Application is thinner than ADR 0001 suggests. If a feature later needs several implementations of a port
  (e-mail, payments, AI tools), the port goes in Application and the adapters in Infrastructure, as
  `IAccountEmailSender` already does.
