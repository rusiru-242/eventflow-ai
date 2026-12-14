# ADR 0005: Authentication between the API and the AI service

- **Status:** Accepted
- **Date:** 2026-12-14
- **Phase:** 13

## Context
The API sends planning runs to the internal AI service, and the service calls back to read planning context and to
report progress and proposals. Neither side is a person. The AI service processes text written by users, so it is the
component most exposed to prompt injection: whatever it is talked into, its credential must not reach anything a
person can do.

## Decision
1. **A machine identity, not a user.** The service is `ai-service`, with the scopes `ai.read_context` and
   `ai.submit_proposal`. These exist only in `AiServiceIdentity`: no role or user can be given them, and the identity
   holds no human permission. The API validates service tokens with a separate authentication scheme (`AiService`).
   A service token answers 401 on every human endpoint, and a user token answers 401 on every service endpoint.
2. **Short-lived signed tokens (HS256) from one shared secret**, separate from the JWT and QR keys (start-up fails if
   it equals the JWT key or is shorter than 32 bytes).

   | Direction | `iss` | `aud` | `sub` | Lifetime |
   |---|---|---|---|---|
   | API to AI service | `eventflow-api` | `eventflow-ai-service` | `eventflow-api` | 2 minutes |
   | AI service to API | `eventflow-ai-service` | `eventflow-api-service` | `ai-service` (`scp`: the scopes) | 2 minutes |

   Both sides require `exp`, allow 30 seconds of clock skew and refuse a token that lives longer than 5 minutes. The
   separate issuer and audience per direction stop a token being replayed back to its sender.
3. **Rotation without downtime.** Each side signs with `SharedSecret` and also accepts `PreviousSharedSecret`
   (`SERVICE_SHARED_SECRET_PREVIOUS` in the service). To rotate: give the receiving side the new secret as current and
   the old one as previous, then do the same on the other side, then remove the previous value.
4. **Secrets come from user-secrets or the environment.** Locally `scripts/dev/set-dev-secrets.ps1` creates
   `AiService:SharedSecret` and `scripts/dev/run-ai-service.ps1` hands it to the service; neither prints it.
5. **Network.** The AI service is internal: it is not meant to be reachable from the internet, and the token is still
   required there. TLS between the two is part of deployment (Phase 19).

## Alternatives
- **RS256 key pairs:** neither side could forge the other's tokens. With two services run by one operator this adds
  key distribution for little gain; revisit if a third service appears or the two are run by different parties.
- **mTLS or a platform identity:** depends on the hosting choice, which is Phase 19.
- **A static API key header:** no expiry, and a leaked log line would be a permanent credential.

## Consequences
- Whoever holds the shared secret can act as either service. Its reach is still limited to reading planning context for
  events with an active run and writing proposals that a person must review.
- Tokens are not checked for replay within their lifetime; the callbacks are idempotent and bound to the current
  dispatch (`dispatchId`), so a replay changes nothing.
