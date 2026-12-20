# ADR 0011: Rate-limit policy

Status: accepted (Phase 18)

## Context
Phases 2–17 added limits one endpoint at a time (login, register, forgot/reset, refresh, contact, attendee export, audit
export, device registration, the notifications hub). Phase 18's review asked for the full list to be a decision, not an
accident, and found two gaps: QR check-in (an online guessing target for ticket payloads) and the endpoints that queue AI
runs (each one is paid model work).

## Decision
1. **One mechanism**: ASP.NET Core's built-in rate limiter, fixed window, partitioned by client IP, no queue. A global
   limit (`RateLimiting:PermitLimit` per `WindowSeconds`, default 1000/60 s) covers everything; named per-minute policies
   tighten the sensitive endpoints. Rejections are 429 ProblemDetails (`urn:eventflow:problems:rate-limited`) with
   `Retry-After`; `Retry-After` is exposed to browsers by CORS.
2. **Partition by IP, not by user**, because the limiter runs before authentication. Behind a proxy the IP is the forwarded
   one only from trusted proxies (`ForwardedHeaders:KnownProxies`), so a client cannot choose its own bucket.
3. **Policies and defaults**

   | Policy | Endpoints | Default / min |
   |---|---|---|
   | `auth-login` | login | 10 |
   | `auth-register` | register | 5 |
   | `auth-forgot-password` | forgot, reset | 3 |
   | `auth-refresh` | refresh | 30 |
   | `contact` | anonymous contact form | 3 |
   | `attendee-export`, `audit-export` | CSV exports | 5, 3 |
   | `devices` | push token registration | 20 |
   | `notifications-hub` | SignalR negotiate/connect | 60 |
   | `check-in` (new) | `POST /checkins/scan` | 240 |
   | `ai-runs` (new) | venue/equipment/budget run starts, workflow stages, planning requests | 30 |

   The check-in limit is generous because a door team shares one IP and scans a few tickets a second at peak; a guessing
   script needs orders of magnitude more. The AI limit sits *in front of* the per-event daily cap and the per-user quota,
   which stay the real cost controls.
4. **Every limit is configuration** (`RateLimiting:*`), tested at its production default (`RateLimitTests`).

## Consequences
- Several users behind one NAT share a bucket. The defaults leave room for that; an operator can raise them without a code
  change.
- A per-user limit would be fairer for authenticated routes. It would need the limiter after authentication (a middleware
  order change that also lets unauthenticated floods reach the JWT validator), so it is deferred and listed as a risk.
- The in-process limiter is per API instance. With more than one instance behind a load balancer the effective limit is
  multiplied by the instance count; a shared store is a hosting decision (Phase 19).
