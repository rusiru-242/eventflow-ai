# EventFlow AI — UI Design System

How the web app looks and behaves, and how to extend it. The Flutter app uses the same colours, type scale and
radius (see [Mobile](#mobile)). Live catalogue: run `npm run dev` in `frontend/` and open
<http://localhost:5173/dev/ui> (development builds only).

## 1. Principles

- **Calm SaaS:** indigo/violet primary on slate neutrals, white space, few borders, one accent per screen.
- **AI is marked, not shouted:** a subtle violet tone (`status-ai`, `--ai-gradient`) for anything an agent made.
- **Honest UI:** pages that later phases build say so ("This page is built in Phase NN"). No sample or fake data.
- **Accessible by default:** WCAG 2.1 AA, keyboard first, status never by colour alone.

## 2. Tokens

All tokens live in one file, `frontend/src/index.css`, as CSS variables. Tailwind v4 turns them into utilities
(`@theme` for theme-independent values, `@theme inline` for colour roles that switch with the theme).

### Colour roles

Each role has a matching `-foreground` for text on it. Light values are in `:root, .light`; dark values in `.dark`.

| Role | Utility | Use |
|---|---|---|
| `background` / `foreground` | `bg-background`, `text-foreground` | Page |
| `card`, `popover` | `bg-card`, `bg-popover` | Raised surfaces |
| `primary` | `bg-primary` | Main action, active nav item (indigo) |
| `secondary`, `muted`, `accent` | `bg-secondary`, `text-muted-foreground`, `bg-accent` | Quiet actions, secondary text, highlights |
| `destructive`, `success`, `warning`, `info` | `bg-destructive`, `bg-success`, ... | Solid feedback colours (buttons, toasts) |
| `status-{neutral,info,progress,ai,success,warning,danger}` | `bg-status-ai text-status-ai-foreground` | Soft badge tones (StatusBadge) |
| `border`, `input`, `ring` | `border-border`, `ring-ring` | Lines, field borders, focus ring |
| `sidebar-*` | `bg-sidebar` | Portal sidebar |
| `chart-1..5` | `fill-chart-1` | Charts (Recharts) |
| `--ai-gradient`, `--brand-gradient` | `bg-(image:--ai-gradient)` | AI panels; auth brand panel |

### Other tokens

| Group | Tokens |
|---|---|
| Type | `--font-sans` Inter Variable, `--font-mono` JetBrains Mono Variable (both self-hosted via @fontsource). Scale `text-xs` 12/16 · `sm` 14/20 · `base` 16/24 · `lg` 18/28 · `xl` 20/28 · `2xl` 24/32 · `3xl` 30/36 · `display` 48/1.1 |
| Spacing | `--spacing` 0.25rem (Tailwind scale); `--container-content` 80rem |
| Radius | `--radius` 0.625rem; `rounded-sm` … `rounded-4xl` derive from it |
| Shadow | `shadow-xs`, `shadow-card`, `shadow-overlay` |
| Z-index | `--z-header`, `--z-sidebar`, `--z-overlay`, `--z-toast` (use as `z-(--z-header)`) |
| Motion | `--duration-fast` 120ms, `--duration-normal` 200ms, `--duration-slow` 320ms, `--ease-standard`. All animation is disabled under `prefers-reduced-motion: reduce` |

### Theme

Light, dark or system (the default). The choice is stored in `localStorage` under `eventflow.theme` only when the
user picks one; it is a UI preference, never auth data. `public/theme-init.js` applies it before the first paint.
Toggle: the sun/moon button in every header (`ThemeToggle`).

## 3. Components

### Primitives (`src/components/ui/`, shadcn/ui on Radix)

alert-dialog, avatar, badge, breadcrumb, button, card, checkbox, dialog, dropdown-menu, form, input, label,
popover, radio-group, scroll-area, select, separator, sheet, skeleton, sonner (toasts), switch, table, tabs,
textarea, tooltip. Change them only to fix a bug or apply tokens; build product UI from composites.

### Composites (`src/components/`)

| Component | Use |
|---|---|
| `PageHeader` | Title, description and actions at the top of every page |
| `Section` | A titled block within a page |
| `DataTable` | API data: loading, error and empty states, sortable headers, server-side pagination (1-based page, total count), row actions. Sorting and paging are reported to the caller, which refetches |
| `StatusBadge` | Any domain status (see §4) |
| `EmptyState`, `ErrorState`, `LoadingState` | The three non-data states. `ErrorState` shows the ProblemDetails `title`/`detail` as plain text (detail capped at 300 characters), never a stack trace, and offers Retry |
| `ComingSoon` | Placeholder naming the phase that builds the page (and the AI phase, if any) |
| `ConfirmDialog` | Destructive or irreversible actions |
| `FormField`, `TextareaField`, `FormAlert` | React Hook Form + Zod fields with label, description and error wired to `aria-*` |
| `StatCard` | A single figure on a dashboard (real data only) |
| `AppLogo` | The EventFlow mark (original SVG) |
| `Can` / `usePermission()` | Show UI only when the user has a permission (convenience; the API enforces) |
| `Pager` | Previous/next paging for card lists (1-based page, total pages from the API envelope) |
| `NotificationsBell` | Portal header bell: unread badge (`aria-label` "Notifications, N unread"), the latest 5 in a panel, "Mark all read", a link to the notifications page. Live updates come from `LiveNotifications` (SignalR) |

### Organizer portal patterns (`src/features/organizer/`)

- **Readiness first.** Action buttons come from `GET /events/{id}/readiness`: a blocked action is disabled and the
  checklist says what is missing, with a link to the tab that fixes it. The UI never derives its own rules.
- **Mutations** go through `runMutation` (`feedback.ts`), which shows toasts even if the form has unmounted. A 412
  shows "This event was changed elsewhere — reload".
- **AI** screens state that it is not enabled; they never show sample proposals.
- **Charts** use Recharts, loaded lazily with the dashboard (`charts` chunk in `vite.config.ts`). Each chart has a
  text equivalent and uses theme tokens.

### Staff portal patterns (`src/features/admin/`)

- **Permissions shape the screen.** Navigation, pages and actions are filtered by the caller's permissions, and each
  role lands on its own start page (`homePath`). Overview cards appear only for the sections the API returns.
- **Booking calendar** (`booking-calendar.tsx`, grid logic in `calendar-model.ts`): week and month views in the venue's
  time zone. Held, Confirmed and Blocked differ by colour, icon **and** text; a hold shows its time to expiry. Selecting
  an entry offers Confirm / Extend / Release. Holds outside the visible period are listed under the calendar so none is
  missed.
- **Permission matrix** (`roles-page.tsx`): a table with permissions grouped by module and one column per role. Edits
  are collected, saved together with a required reason, and can be discarded. The SystemAdministrator column is read-only.
- **Condition builder** (`condition-builder.tsx`, `rules.ts`): field / operator / value rows combined with all or any,
  with operators limited to the field's type, and a JSON preview of exactly what is sent. The API validates it again.
- **Decisions.** Approve, request changes, reject and override use a dialog; a comment or reason is required where the
  API requires it, and override states its effect first.
- **Audit diff** (`change-table.tsx`): changes as field, before and after, never raw JSON only.

## 4. Status mapping

`src/lib/statuses.ts` maps every backend status enum value to a tone. A unit test reads the enums in
`backend/src/EventFlow.Domain/**/*Status.cs` and fails if a value has no tone. Each tone has a colour **and** an
icon, and the badge always shows the text.

| Tone | Icon | Statuses |
|---|---|---|
| neutral | dashed circle | Draft, Completed, Cancelled, Released, Queued, Pending (AI step), Skipped, Superseded, Used, Retired |
| info | info | Submitted, Validated |
| progress | dot | Scheduled, Executed, Locked, InUse |
| ai | sparkles | Planning, ProposalReady, Running |
| success | check | Approved, Published, Confirmed, Succeeded, Registered, Valid, Available |
| warning | triangle | UnderReview, ChangesRequested, Pending (approval), Held, Maintenance |
| danger | cross | PlanningFailed, Rejected, Failed, TimedOut, Invalid |

Domains: `event`, `approval`, `booking` (venue reservations and resource allocations), `aiWorkflow`, `aiStep`,
`aiProposal`, `registration`, `ticket`, `budget`, `equipmentUnit`. Labels are generated: `ChangesRequested` →
"Changes requested".

## 5. Accessibility rules

- Text contrast ≥ 4.5:1 and focus rings ≥ 3:1 in both themes. `src/styles/contrast.test.ts` computes WCAG contrast
  from the OKLCH tokens; add any new text/background pair to it.
- Every interactive element is reachable and usable by keyboard, with a visible focus ring (`ring-ring`).
- Icon-only buttons have an `aria-label`. Where a control shows text, its accessible name contains that text
  (WCAG 2.5.3).
- Status, errors and validity are never shown by colour alone: add an icon and text.
- One `h1` per page (PageHeader). Landmarks: header, nav (labelled per portal), main, footer. A skip link jumps to
  the main content.
- Loading is announced (`role="status"`), errors interrupt (`role="alert"`).
- Respect `prefers-reduced-motion`.
- The Playwright suite runs axe on the sign-in page, the home page, two portal dashboards and `/dev/ui`, in light
  and dark; serious or critical violations fail CI.

## 6. How to add a page

1. Build the page in `src/features/<area>/<name>-page.tsx`. Use `PageHeader`, the state components, and
   `DataTable` / `FormField` as needed. Load data with TanStack Query from the API; show real data only.
2. Add a lazy module to `src/app/route-modules.ts`: `Venues: lazyPage(() => import('@/features/venues/venues-page'))`.
3. Portal pages: the page is probably already an entry in `src/app/navigation.ts`. Map it in `PORTAL_PAGES`
   (`src/app/route-modules.ts`), keyed `<portal id>:<page path>`, for example `'attendee:tickets': AttendeeTickets`.
   `portalRoute` in `src/app/router.tsx` renders the mapped page inside the entry's permission guard, and every
   unmapped entry as `PortalPlaceholderPage`. Public pages: add the element to `publicPages` in `router.tsx`.
4. Add tests: the page's states, and a guard test if it has its own permission.

## 7. How to add a nav item

Add an entry to the portal's page list in `src/app/navigation.ts`:

```ts
{
  path: 'venues',                         // relative to the portal's base path
  title: 'Venues',                        // page title and breadcrumb
  description: 'Rooms, capacity and availability.',
  permissions: ['venues.manage'],         // any one of these; omit for "any user of this portal"
  phase: 11,                              // the phase that builds it (ComingSoon until then)
  aiPhase: 14,                            // optional: phase adding AI assistance
  nav: { label: 'Venues', icon: Building2 }, // omit for pages reached by link only (e.g. 'events/:id')
}
```

The route, its permission guard, the sidebar item, the breadcrumb and the role tests all use this entry. Then
update the expected navigation in `src/app/navigation.test.ts` and `e2e/expected-nav.ts`; both are written by
hand from the permission matrix in [DATABASE_DESIGN.md §7](DATABASE_DESIGN.md), so a wrong permission shows up
as a failing test.

## 8. Testing

| Layer | Where | Notes |
|---|---|---|
| Unit and component | `src/**/*.test.ts(x)`, Vitest + RTL | `src/test/setup.ts` replaces `@microsoft/signalr` with `src/test/fake-signalr.ts` (`fakeHub.emit(...)` pushes a hub message). Fixtures in `src/test/api-fixtures.ts` |
| Browser flows | `e2e/*.spec.ts`, Playwright `preview` project | `e2e/mock-api.ts` answers every API route the pages call, keeps registrations, tickets, waitlist and notifications in memory per test, and speaks the SignalR JSON handshake over `routeWebSocket` (`notify()` pushes a notification). axe scans in `e2e/a11y.spec.ts` (light and dark) |
| Screenshots | `e2e/screenshots-phase-09.spec.ts` | Writes `docs/screenshots/phase-09/*.png` from the mocked API |
| Organizer, real API | `e2e/real-api-organizer.spec.ts`, `e2e/real-api-screenshots.spec.ts` | Same setup as below with a demo-seeded database. The organizer takes an event from the wizard to the public page; `SCREENSHOTS=1` writes `docs/screenshots/phase-10/*.png` |
| Real API | `e2e/real-api.spec.ts`, `playwright.real-api.config.ts` | Not part of CI. Runs a built web app against a local API and a throwaway local database (never Neon): `REAL_WEB_URL` (default `http://localhost:4175`), `REAL_API_EMAIL` and `REAL_API_PASSWORD` come from the environment. Registers, opens the ticket QR, cancels and watches the bell update live |

## Mobile

`mobile/lib/core/theme/app_tokens.dart` holds the same colour roles (`AppPalette`, light and dark, converted from
the OKLCH tokens to sRGB), radius and type scale; `app_theme.dart` builds the Material 3 `ThemeData` from them.
Widgets read extra roles with `AppPalette.of(context).statusSuccess`. A frontend unit test
(`src/styles/mobile-tokens.test.ts`) recomputes the colours from `index.css` and fails if the Dart file drifts.
Inter is bundled (`mobile/assets/fonts`, SIL Open Font License), so the app needs no font download.

- **Navigation:** a bottom bar built from permissions (Discover, Tickets, My events, Approvals, Alerts); the account
  is in the app bar. Detail screens are pushed above it.
- **States:** every screen that loads uses `AsyncView` (loading, error with retry, empty, content, pull to refresh)
  from `lib/shared/widgets/states.dart`.
- **Status:** `StatusChip` shows an icon, a word and the status colour; colour is never the only signal.
- **Accessibility:** 48 dp targets (`MaterialTapTargetSize.padded`), semantics labels on icons and the QR code, live
  regions for scan results and errors, and layouts that scroll. Widget tests run the screens at 2.0 text scale in
  light and dark.
- **Times and money:** times in the event's time zone with its offset; money from the API's decimal strings.
- **The QR code** is always black on white, and the screen brightens while it is shown.

### Repeatable real-API runs
The real-API specs hold equipment, reserve venues and confirm bookings, so holds from an earlier run change the next one. Start every
run from a fresh database: `powershell -File scripts/dev/real-api-db.ps1 -Action Reset -DemoPassword <demo password>` removes only
its own container (`ef-realapi-verify` by default), creates a throwaway Postgres on localhost, applies the migrations and seeds the
demo data. It writes the connection string to `%TEMP%\eventflow-realapi\connection.txt` (never printed) and never touches Neon or
your secrets. `-Action Down` removes the container. Logins are rate-limited, so `e2e/real-api-helpers.ts` caches tokens and waits out
a "Too many attempts" answer once instead of failing; the resource and venue specs use it (the older real-API specs still sign in
themselves).
