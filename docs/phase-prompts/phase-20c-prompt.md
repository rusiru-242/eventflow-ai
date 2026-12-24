# Phase 20C (web): restyle the React web app to a new design

Branch: `git switch main && git pull && git switch -c phase/20c-web-ui`. Never commit to `main`. Presentation only; this
phase touches `frontend/` (plus docs and the CI script that lists the screenshot specs). The mobile UI is a separate phase.

## Design source

An export of the design (one folder per screen with `screen.png` and `code.html`, plus a token document) is kept
**outside version control** (`design/` is in `.git/info/exclude`; never commit it, the licence of its photos and sample
data is unclear). Do not copy its photos or sample data into the app: use API images with a neutral placeholder, and a
CSS/SVG abstract teal composition for the landing hero that the owner can swap through one documented asset
(`frontend/src/lib/site-config.ts`).

## Visual language

Teal `#2FA8A8` / aqua `#5FE0E0` / dark `#0A1516` and `#002020` / light background `#F0FCFD`; error `#BA1A1A`;
warning `#B45309` on `#FEF3C7`. Plus Jakarta Sans for the UI, Playfair Display italic 500 for the single accent word of a
large heading, Red Hat Mono 500 for small uppercase bracketed labels (`[ UPCOMING EVENTS ]`). Tight display headings, pill
chips, flat cards with thin borders, "↗" affordances, alternating white / aqua / near-black bands on public pages, a calm
data-dense variant inside portals. Light and dark through the existing theme mechanism.

## Scope

1. Design tokens: replace the indigo/violet tokens with the new palette (light and dark), one central place.
2. Public site: landing, events listing, event detail, sign in / register / forgot / reset password, attendee portal.
3. Staff portals: new tokens, type, shells and states; bespoke treatment only for the organizer dashboard and the
   approval center. Everything else inherits through shared components. List what got a bespoke treatment.
4. Shared components restyled (no per-page styling) plus `SectionLabel` and `EditorialHeading`.

## Hard constraints

- No change to API contracts, `openapi/v1.json`, generated clients, query hooks, stores, the auth/cookie/refresh flow,
  routes, permissions, SignalR or behaviour. No new features. A design element without real data behind it is omitted:
  no fake numbers, testimonials, statistics or sponsors. Keep the real "AI-assisted — review before acting" text.
- Strict CSP unchanged: fonts self-hosted through `@fontsource` (Latin subset, only the needed weights, `font-display:
  swap`, critical font preloaded, size-adjusted fallbacks). Icons stay on the existing library.
- Every JS chunk under 500 kB; no layout shift from fonts; Lighthouse performance / accessibility / best practices / SEO
  at the previous levels on landing, events, event detail, sign in and the organizer dashboard.
- WCAG AA contrast in both themes (a unit test computes the token pairs and fails below 4.5:1 for text), focus rings,
  44 px touch targets on mobile, reduced motion, landmarks, axe clean in light and dark.
- 320 px to 1920 px without horizontal scroll; huge headings survive 200% zoom.

## Proof

Vitest, Playwright (mock and real API; Chromium, Firefox, WebKit), axe light and dark, Lighthouse before/after,
`check:api` clean, the full real-API script, screenshots of every redesigned page (light/dark, desktop/mobile) in
`docs/screenshots/phase-20c-web/`. Report pages redesigned vs inherited, omitted elements, contrast adjustments, font
strategy and bundle impact, Lighthouse numbers, anything unverified.

Hard rules as in earlier phases: never connect to Neon, never print secrets, stop only your own processes, check free
disk space, do not weaken tests. The owner opens the PR, merges with "Create a merge commit" and tags `phase-20c`.
