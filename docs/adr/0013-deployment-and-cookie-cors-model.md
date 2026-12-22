# ADR 0013: Deployment topology, cookie and CORS model

Status: accepted (Phase 19) — **the same-origin gateway deviates from "web as a static site"; the owner is asked to confirm it.**

## Context
v1.0 runs on a Docker-based PaaS (target Render, kept provider-neutral), one instance per service, without a custom domain: each service
gets a host name such as `eventflow-web.onrender.com` and `eventflow-api.onrender.com`. The refresh token lives in an `HttpOnly`,
`SameSite=Strict`, path-limited cookie set by the API (ADR/SECURITY §3, §6).

`onrender.com` is on the Public Suffix List, so two such sub-domains are different **sites**, not just different origins.
A `SameSite=Strict` (or `Lax`) cookie set by the API is then never sent on the web app's `fetch` to the API. `SameSite=None; Secure` would
send it, but browsers increasingly block third-party cookies (Safari ITP, Chrome's phase-out), so sign-in would silently stop surviving a page reload
on some browsers. Weakening the cookie to `None` would also give up the CSRF protection `Strict` provides for refresh and logout.

## Decision
1. **Same-origin gateway.** The web service is a small nginx container (`frontend/Dockerfile`): it serves the static build and proxies `/api/`, `/hubs/`
   and `/health/` to the API over the private network. The browser talks to one origin, `VITE_API_BASE_URL` is that origin, and the cookie stays first-party with `SameSite=Strict`.
   **The authentication design is unchanged.** (A pure static site is still supported where the web app and API share a registrable domain: the
   generated `dist/_headers` carries the security headers.)
2. **Configurable, safe-by-default cookie.** `Auth:RefreshCookie:SameSite` (`Strict` default, `Lax`, `None`) and `Auth:RefreshCookie:Domain` exist for other topologies
   (for example `app.example.org` + `api.example.org` with `Domain=example.org`, which is same-site, so `Strict` still works). `None` forces `Secure`. The cookie is `Secure` outside Development and its path stays `/api/v1/auth`.
3. **CORS** stays an exact allow-list (`Cors:AllowedOrigins`, https only in Production, no wildcard, credentials allowed). With the gateway the browser makes no
   cross-origin calls; the allow-list still matters for the mobile app's web views, tools and the day a split topology is used. Production refuses empty, http or localhost origins.
4. **Forwarded headers.** The API trusts `X-Forwarded-*` only from configured `KnownProxies`/`KnownNetworks` (never "everything"; Production refuses an empty list unless
   `AllowNoTrustedProxies` is set explicitly). nginx forwards one client address, so rate limits and audit see the real client.
5. **TLS and HSTS.** The platform edge terminates TLS and redirects. HSTS is sent by the API and (only when the forwarded protocol is https) by the gateway.
   `Https:RedirectEnabled` (default off) exists for hosts that do not redirect.
6. **The AI service is private** (no public URL); it authenticates with the existing service token. Only the API reaches the database.
7. **Migrations are never applied by the app.** The schema is applied by a human with `neon-setup.ps1`; the API fails fast with a clear message when it is behind.
8. **E-mail is optional at start.** Without a configured Resend sender the app runs, reports DISABLED (health + log), and registration/reset answer 503 until configured.
9. **Data-protection keys** are stored in the database (migration 10) so deploys keep them.

## Consequences
- One more container (nginx) and a build-time API URL; the web build is not a pure CDN asset. Free-tier cold starts apply to the gateway as well.
- Cookies work in every browser without third-party-cookie dependence; the mobile app is unaffected (token in the body).
- Switching to a custom domain later needs only configuration (`Domain`, origins) and a rebuild of the web app.
- Scaling out needs a SignalR backplane and a shared rate limiter first (DEPLOYMENT §7).

## Not verified
Render-specific names, proxy ranges and plan limits: see DEPLOYMENT §11.
