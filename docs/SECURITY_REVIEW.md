# EventFlow AI — Security review (Phase 18)

Scope: the API, the web app, the AI service and the delivery pipeline as they stand at the end of Phase 18, reviewed with
tests that run in CI wherever a check could be automated. This is a review of what was **tested**, not a certificate: §10
lists what was not examined. Nothing here was run against Neon or against Google (Gemini).

## 1. Method

- Every check below is either an automated test (named, runs in CI) or a recorded manual capture (command given).
- Findings were fixed in the same phase when they were in scope; each fix has a regression test. Findings not fixed are in §9.
- No secrets were read or printed; the throwaway Postgres, keys and demo password used in the runs were generated locally.

## 2. Authorization

| Check | How | Result |
|---|---|---|
| Every operation has a declared expectation | `Security/AuthorizationMatrixTests`: the matrix is **generated from `openapi/v1.json`**; a new endpoint without a declared rule fails the test | pass |
| Guest (no token) on every non-anonymous operation | same, one theory row per operation | 401 everywhere except the declared anonymous endpoints |
| Six roles against the feature catalog | `EndpointPermissionTests` (existing) plus the matrix for account endpoints | pass; 403 for a missing permission |
| AI service identity on human endpoints | matrix: the service token gets 401/403 on every human operation and works only on its own scoped intake endpoints | pass |
| Object-level access (IDOR) | `Security/ObjectLevelAccessTests`: a second organizer who holds every organizer permission cannot read or change the first organizer's event, budget, tickets, registrations, waitlist, AI runs, proposals, workflow or allocations | 404 (existence not leaked), control reads prove the data exists |
| Registrations, tickets, waitlist entries | same file | owner only |

## 3. Authentication and tokens

`Security/TokenAttackTests` sends hostile bearer tokens to a protected endpoint; each must be 401 and never reach a handler:
`alg: none` with administrator claims; an asymmetric header (algorithm confusion); wrong audience; wrong issuer; expired;
payload edited after signing; correctly signed token for a user that does not exist; stale security stamp. Login answers
identically for an unknown e-mail and a wrong password (no account enumeration). Refresh-token reuse detection, rotation,
lockout and password-reset behaviour were covered in Phase 03 tests and are unchanged.

## 4. Input and output handling

`Security/InputHardeningTests` (15 tests):

- 11 injection probes (SQL, NoSQL, JNDI, path traversal, script tags, NUL) in **every string query parameter of every GET
  operation**, taken from the OpenAPI document: no 5xx, no database text (`npgsql`, `syntax error`, SQLSTATE codes, stack
  frames) in any body. Raw SQL in the API uses EF Core's interpolated overloads (`FromSql`, `ExecuteSqlAsync`, which bind every `{value}` as a parameter) or constant text; the only two `ExecuteSqlRawAsync` calls take constant text (an advisory lock and the seeder).
- Sort allow-list: an unknown `sort` field is a 400, not an `ORDER BY` of attacker text.
- Mass assignment: extra properties (`id`, `status`, `organizerId`, `roles`, …) on event create, registration and profile
  update are ignored; stored values are the server's.
- Malformed JSON, wrong content type, an oversized field and a NUL character in a JSON string: 400/415, never 500.
- Kestrel limits (1 MiB request body, 32 KiB headers) and no `Server` header, asserted on the configured options (the
  in-memory test server does not enforce Kestrel limits).
- CSV formula neutralisation (`=`, `+`, `-`, `@`, tab, CR): 12 unit and property tests on `AttendeeExportService.Cell`, which
  the audit export also uses.
- Output: ProblemDetails text is shown as plain text by the web app (React escaping, capped at 300 characters); the CSP
  forbids inline scripts.

## 5. Web and API headers (captured live)

Captured with `curl -i` against a locally running API (`:5090`, Development) and the production build under `vite preview`
(`:4175`).

| Header | API | Web (preview) |
|---|---|---|
| `Content-Security-Policy` | `default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'` | `script-src 'self'`, `connect-src 'self' <API origin> ws://<API origin>`, `frame-ancestors 'none'` and the rest of `productionHeaders()` |
| `X-Content-Type-Options` | `nosniff` | `nosniff` |
| `X-Frame-Options` | `DENY` | `DENY` |
| `Referrer-Policy` | `no-referrer` | `strict-origin-when-cross-origin` |
| `Permissions-Policy` | camera, geolocation, microphone, payment, … denied (added in Phase 18) | same family |
| `Cache-Control` | `no-store` on responses to requests that carry an `Authorization` header (added in Phase 18) | n/a (static) |
| `Strict-Transport-Security` | `max-age=31536000; includeSubDomains`, **outside Development, on HTTPS only** (added in Phase 18; asserted by test; absent in the Development capture by design) | the web host must send it (Phase 19) |
| `Server` | removed | n/a |
| CORS | allowed origin is echoed with `Allow-Credentials: true`; an unlisted origin gets no `Access-Control-Allow-Origin`; its preflight gets 204 with no CORS headers | n/a |

Not done: HTTPS redirection (TLS ends at the host, Phase 19); `ForwardedHeaders` trusted proxies (Phase 19).

## 6. AI red team (no live model)

`ai-service/tests/test_red_team.py` drives all four agents (planning, venue, resource, budget) with a scripted model and
hostile data: instruction text in event titles, descriptions, venue and item names and notes; delimiter-closing text
(`</event_data>`); fake tool calls; JSON-in-JSON; links and venue ids that were not in the candidate set; and over-long or
mis-shaped currency, time-zone and money fields. Asserts: no extra outbound calls, no id or link outside the candidate set,
no hostile text echoed as an instruction field, the proposal still validates as v1.

Findings fixed (see §8): the data-block delimiter could be closed through any unscrubbed field; free-text `currency`,
`timeZone` and money fields were passed into the proposal. The backend independently re-validates every proposal against the
run's own candidate set (closed set, backend-computed prices), and agents only propose; nothing executes without the owner's
approval. A real model's behaviour under attack is **not** tested here (no live calls were made).

Also tested earlier and still passing: tier guard (a free-tier model is refused data unless explicitly allowed), data
minimisation, daily request caps, per-agent budgets, concurrency cap (503 busy) and graceful shutdown.

## 7. Supply chain, secrets, logs

| Check | Command or workflow | Result |
|---|---|---|
| npm advisories | `npm audit` (frontend) | 0 vulnerabilities |
| NuGet advisories | `dotnet list package --vulnerable --include-transitive` | none |
| Python advisories | `pip-audit` (ai-service venv) | none |
| Secret scan, full git history | gitleaks with `.gitleaks.toml` | clean after allow-listing 7 false positives (test fixtures and placeholders, each justified in the file) |
| Licences | npm and NuGet allow-list, `scripts/ci/python-license-check.py` | all allowed (FluentAssertions stays on 7.x, Apache-2.0) |
| SBOM | CycloneDX for the three stacks, uploaded as workflow artifacts | produced |
| Dependency updates | `.github/dependabot.yml` (npm, NuGet, pip, pub, GitHub Actions; weekly) | configured |
| Log and privacy leak scan | `scripts/ci/log-leak-scan.py` over the API, AI service and web logs of a full real-API run (about 240,000 lines): JWT shapes, refresh-token shapes, signing keys, passwords, the demo password, private keys, API keys | see below |

The first scan found **294 hits of one kind**: the JWT bearer handler logged authentication failures at `Information`, and
the message names the signing-key thumbprint. Fixed by raising `Microsoft.AspNetCore.Authentication` to `Warning` in
`appsettings.json` and `appsettings.Development.json`; the scanner's refresh-token pattern was also tightened (it had matched
type names) and has a self-test that plants a token and requires it to be found. The scan of the final build is in §11.

The workflows are in `.github/workflows/security.yml`. They are **not** required checks until the owner adds them to branch
protection.

## 8. Findings and fixes

| # | Finding | Severity (my rating) | Status | Test |
|---|---|---|---|---|
| S1 | A NUL character in a query value or JSON string made PostgreSQL reject the statement and the API answered **500** | Medium (error-path robustness; no data exposure) | Fixed: NUL in path/query is a 400 in middleware; SQLSTATE 22021/22P05 is mapped to a 400 `validation` | `InputHardeningTests` |
| S2 | No request-body or header size limit configured (Kestrel default 30 MB body) | Medium (resource exhaustion) | Fixed: 1 MiB body, 32 KiB headers, `Server` header off | `InputHardeningTests` (options) |
| S3 | AI data block could be closed by text in an unscrubbed field (`event.timeZone`) | Medium (prompt injection) | Fixed: `<` `>` escaped in `wrap_data`; currency, time zone and money fields are shape-checked | `test_red_team.py` |
| S4 | Hostile `currency` / `budgetCeiling` strings were echoed into proposals | Low | Fixed with S3's shape checks | `test_red_team.py` |
| S5 | Signing-key thumbprint written to logs at Information on every token failure | Medium (information disclosure into log stores) | Fixed (log level) | leak scan self-test, `log-leak-scan.py` |
| S6 | QR check-in and AI run starts had only the global rate limit | Medium (abuse and AI cost) | Fixed: 240/min and 30/min per client IP | `RateLimitTests` |
| S7 | No HSTS, no `Permissions-Policy`, authenticated responses cacheable by intermediaries | Low–Medium | Fixed (HSTS outside Development, HTTPS only) | `SecurityHeadersTests` |
| S8 | Apply-fix on a budget could race with another change and record advice that no longer applied | Medium (integrity) | Fixed: provenance written inside the locked budget transaction | budget-advice integration tests |
| S9 | `PUT /settings` last-write-wins (lost update) | Low | Fixed: ETag / `If-Match` with 428 / 412, UI sends it | settings tests |
| S10 | `GET /budgets` loaded and filtered everything in memory (a heavy list is a cheap denial of service) | Low | Fixed: paged and filtered in SQL | `BudgetListFilterTests` |
| S11 | Secret scan had no configuration, so fixtures would have failed CI | Info | Fixed: `.gitleaks.toml` | workflow |

## 9. Known limits, not fixed

- **Rate limits are per client IP and per API process.** Behind a proxy without `ForwardedHeaders:KnownProxies`, every client
  shares one bucket; with several API instances the effective limit is multiplied. Fix with hosting (Phase 19).
- **Rate limits run before authentication**, so they cannot be per user.
- **No MFA** and no e-mail delivery; outside Development registration answers 503 until a sender is configured.
- **Refresh-token and revocation limits** as in SECURITY.md §9 (up to 60 s access-token revocation delay).
- **Data-protection keys** are not persisted or shared across instances.
- **Stale endpoint summary:** the `ExecuteProposal` OpenAPI summary still says "501 ai-not-enabled until Phase 17". It is text
  only (the endpoint works); fixing it needs an OpenAPI and client regeneration, left for Phase 19/20.
- **An anonymous first page load** calls `POST /auth/refresh`; the expected 401 appears as a console error (and lowers the
  Lighthouse best-practices score to 93).
- **Hub fan-out** to many connected clients was not load-tested for latency (only connection capacity).

## 10. Not examined

Penetration testing by a third party; the production hosting, TLS configuration and network layout (Phase 19); the Neon
database roles and network rules; denial of service at the network layer; the mobile app's platform storage (Keychain /
Keystore behaviour on real devices); how a real LLM behaves under prompt injection (needs the user's key; see
`QA_MANUAL_CHECKLIST.md`); e-mail and push delivery.

## 11. Final-build log scan

Recorded in `docs/TEST_REPORT.md` §6 (the scan of the last real-API run on the final build).
