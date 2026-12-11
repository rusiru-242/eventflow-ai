# EventFlow AI — Phase 04: UI/UX Design System & Frontend Foundation

## Git (do this first)
git switch main && git pull && git switch -c phase/04-design-system
All commits go to phase/04-design-system. Follow CLAUDE.md. Never commit to main.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SECURITY.md and the current frontend (Phase 03 added the auth pages, the auth store, the API client and /me). GET /api/v1/me returns roles and permissions.
Phase 03 risks to respect:
- Keep the auth pages' accessible labels and button names unchanged (tests use them); restyle only.
- Add a Content Security Policy.
- Lazy-load routes (the React chunk is already 311 kB).
- Credentialed CORS: do not change origins/ports without updating Cors:AllowedOrigins.
No backend business features in this phase. Never connect to Neon; never read secrets.

## Phase objective
A consistent, accessible design system and the application shell for all four web areas (Public, Attendee, Organizer, Admin), wired to real authentication and permissions. Page bodies for later phases are honest placeholders, never fake data.

## 1. Design tokens and theme
- Visual direction: calm, modern, professional SaaS. Primary = indigo/violet family; neutral = slate; semantic colors: success (green), warning (amber), danger (red), info (sky). AI-related accents may use a subtle violet gradient, used sparingly.
- Define all tokens as CSS variables in one place (Tailwind v4 @theme + shadcn variables): colors (light and dark), radius, spacing scale, shadows, font sizes and line heights, z-index layers, motion durations.
- Typography: Inter (self-hosted via @fontsource, no external font CDN because of CSP), with a mono font for codes/IDs.
- Light and dark themes with a toggle (system default, user choice remembered in localStorage — UI preference only, never auth data).
- WCAG 2.1 AA: text contrast ≥ 4.5:1 in both themes, visible focus rings, prefers-reduced-motion respected. Add an automated contrast check test for the token pairs.

## 2. Component library (shadcn/ui + composites)
Add the shadcn primitives the app will need: button, input, textarea, label, select, checkbox, radio-group, switch, dialog, alert-dialog, dropdown-menu, sheet, popover, tooltip, tabs, card, badge, avatar, separator, skeleton, table, sonner (toasts), breadcrumb, scroll-area, form helpers for React Hook Form.
Shared composites in src/components:
- PageHeader (title, description, breadcrumbs, actions)
- DataTable (TanStack Table: sorting, server-side pagination props, empty/loading/error states, row actions)
- StatusBadge with a single mapping for every event status from DATABASE_DESIGN (Draft … Rejected), approval statuses, reservation/allocation statuses and AI workflow statuses (consistent colors + text, never color alone)
- EmptyState, ErrorState (with retry, shows ProblemDetails title/detail safely), LoadingState/skeletons
- ComingSoon placeholder: "This page is built in Phase NN — <phase name>" (used for every not-yet-built page)
- ConfirmDialog, FormField wrappers (RHF + Zod, accessible error messages), StatCard, Section
- AppLogo (text + simple SVG mark, original design)

## 3. Layouts and navigation
- PublicLayout: top nav (Home, Events, Features, About, Contact, Sign in / Register or user menu), footer. Responsive with a mobile menu.
- PortalLayout (shared by Attendee/Organizer/Admin): collapsible sidebar, top bar with breadcrumbs, theme toggle, notifications bell (placeholder until Phase 09), user menu (profile, my account, sign out, sign out everywhere). Mobile: sidebar becomes a sheet.
- A portal switcher in the user menu showing only portals the user can access.
- Navigation config is data-driven: each item declares path, label, icon (Lucide), required permission(s) and the phase that builds it.

Routes (all lazy-loaded; every unbuilt page uses ComingSoon with the right phase):
Public: / , /about, /features, /events, /events/:slug, /contact, /login, /register (+ existing auth routes) — Phase 09
Attendee (/app): dashboard, discover, registrations, tickets, tickets/:id, notifications, profile — Phase 09
Organizer (/organizer): dashboard, events, events/new, events/:id, events/:id/planning, events/:id/proposal, events/:id/venues, events/:id/resources, events/:id/budget, events/:id/approvals, notifications, profile — Phase 10 (AI-related pages note Phase 13–17)
Admin (/admin): overview, users, roles, events, venues, resources, budgets, approvals, ai-workflows, audit-logs, settings — Phase 11
Keep /me working (restyled) and link it from the user menu.

Portal access:
- Attendee portal: any authenticated user.
- Organizer portal: events.create or events.read_own.
- Admin area: any staff permission (users.manage, roles.manage, venues.manage, equipment.manage, approvals.decide_assigned, audit.read, ai.monitor, settings.manage, …). Inside it, each nav item and route is gated by its own permission (a VenueManager sees only venue-related items).
- Route guards: unauthenticated → /login?returnTo=…; authenticated without permission → a styled 403 page. Styled 404 page. A top-level error boundary page.
- After login, redirect to returnTo or to the user's "home" portal (admin staff → /admin, organizer → /organizer, else /app).
- usePermission() / <Can permission="…"> helpers. Remember: UI gating is convenience only; the backend enforces.

## 4. Auth pages and /me restyle
Restyle login, register, check-email, confirm-email, forgot/reset password and /me with the design system (split-screen auth layout with brand panel on large screens). Keep labels/button names identical.

## 5. Security headers and CSP
- Frontend: add a strict CSP for production builds (default-src 'self'; script-src 'self'; style-src 'self' (allow what Tailwind/shadcn actually need, ideally no 'unsafe-inline'); img-src 'self' data:; font-src 'self'; connect-src 'self' + the API origin from env; frame-ancestors 'none'; base-uri 'self'; form-action 'self'). Document how it will be served as an HTTP header by the host in Phase 19; meanwhile apply it via a Vite plugin/meta for preview builds. Dev server may relax it for HMR — document exactly what is relaxed.
- Backend: add a small security-headers middleware for API responses (X-Content-Type-Options: nosniff, Referrer-Policy: no-referrer, X-Frame-Options: DENY, a restrictive CSP for API/JSON responses that does not break Swagger UI in Development). Add a test.

## 6. Performance
- Route-level code splitting; vendor chunks sensible; no chunk over 500 kB; report final sizes.
- Prefetch the portal chunk after login.

## 7. Mobile (theme parity only)
In mobile/lib/core/theme: define the same color tokens (light/dark), typography scale and radius as Flutter ThemeData/ColorScheme so both apps share one look. Apply to the existing ping screen. No new features.

## 8. Developer UI page
/dev/ui (Development builds only, excluded from production bundle): shows tokens, typography, every component and every StatusBadge variant in light and dark.

## Tests
- Vitest + RTL: route guards (unauthenticated, forbidden, allowed), navigation filtering per role (Attendee, EventOrganizer, VenueManager, ResourceManager, EventApprover, SystemAdministrator — use the real permission sets from DATABASE_DESIGN §7 via a shared fixture), StatusBadge mapping covers every status value, DataTable states, ErrorState with ProblemDetails, theme toggle persistence, ComingSoon shows the right phase.
- Existing Phase 03 tests must still pass unchanged.
- Playwright (add it now, Chromium only): with the API mocked via page.route, sign in as each of the 6 roles and assert the visible navigation and the landing portal; a forbidden URL shows 403; dark mode toggle works. Add an npm script test:e2e. Add it to the frontend CI workflow (install browsers with caching).
- Accessibility: @axe-core/playwright scan on the login page, a portal dashboard and /dev/ui — no serious/critical violations.
- Mobile: widget test for theme light/dark.

## Documentation
- docs/SYSTEM_ARCHITECTURE.md: frontend architecture section (folders, routing, guards, data fetching, state, theming).
- docs/UI_DESIGN_SYSTEM.md (new): tokens, components, status color mapping, accessibility rules, how to add a page and a nav item.
- docs/SECURITY.md: CSP and security headers.
- docs/PROJECT_PROGRESS.md: Phase 04 → "In review".
- Save this prompt as docs/phase-prompts/phase-04-prompt.md.

## Acceptance criteria
- All checks pass: scripts/check.ps1 (all four apps), frontend lint/test/build, Playwright e2e, axe scans; backend tests including the new security-headers test.
- Each of the 6 roles sees exactly the navigation its permissions allow; forbidden routes show 403.
- Light and dark themes both meet AA contrast for the token pairs.
- No production chunk over 500 kB; routes are lazy-loaded.
- Phase 03 auth tests pass unchanged; real login against a local API still works (headless check).
- No fake data anywhere; unbuilt pages clearly say which phase builds them.

## Git
Commit in logical steps on phase/04-design-system, e.g.:
feat(web): add design tokens, theming and fonts
feat(web): add shadcn components and shared composites
feat(web): add portal layouts, navigation and route guards
feat(web): restyle auth pages and account page
feat(security): add CSP and API security headers
feat(mobile): align Flutter theme with design tokens
test(web): add guard, navigation, e2e and accessibility tests
docs: document design system and frontend architecture
Push: git push -u origin phase/04-design-system

## Completion report
1. Summary (with screenshots saved to docs/screenshots/phase-04/: login light/dark, attendee/organizer/admin shells, 403 page, /dev/ui)
2. Packages added (versions)
3. Files created/changed (grouped)
4. Commands and results; test counts; final bundle sizes
5. Acceptance checklist with evidence
6. What the human should check manually
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 05
