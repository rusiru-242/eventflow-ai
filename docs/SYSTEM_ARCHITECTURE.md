# EventFlow AI — System Architecture

Components, boundaries, data flow and deployment topology. The foundational structure is recorded in [ADR 0001](adr/0001-monorepo-and-layered-backend.md).

> Updated every phase as the architecture evolves (see [PROJECT_PROGRESS.md](PROJECT_PROGRESS.md)).

## Frontend architecture (web)

The web app (`frontend/`) is a single-page React app that talks only to the EventFlow API. It never sees a
database, a secret or another service. Design tokens, components and accessibility rules are in
[UI_DESIGN_SYSTEM.md](UI_DESIGN_SYSTEM.md).

### Layers

| Folder | Holds |
|---|---|
| `src/app/` | App shell: `router.tsx` (route table), `navigation.ts` (portals and nav items), `guards.tsx`, `route-modules.ts` (lazy chunks), `phases.ts`, `query-client.ts` |
| `src/layouts/` | `RootLayout` (toasts, tooltips, suspense), `PublicLayout` (marketing header and footer), `PortalLayout` (sidebar, top bar, breadcrumbs) |
| `src/pages/` | Pages shared by every portal: 403, 404, route error, placeholders |
| `src/features/<area>/` | One folder per business area: pages, API calls (TanStack Query), schemas (Zod) |
| `src/components/` | Shared composites (PageHeader, DataTable, StatusBadge, states, forms); `components/ui/` holds the shadcn/ui primitives |
| `src/lib/` | API client, permission helpers, status mapping, theme store, error text |
| `src/stores/` | Zustand stores for client state (the in-memory session) |
| `src/dev/` | `/dev/ui` component catalogue: development builds only |

Server state lives in TanStack Query (`['me']` holds the signed-in user, with roles and permissions). Client state
lives in Zustand (the access token, in memory only; the theme). Forms use React Hook Form with Zod schemas.

### Routes and portals

| Area | Path | Who | Built in |
|---|---|---|---|
| Public site | `/`, `/events`, `/events/:slug`, `/features`, `/about`, `/contact` | Everyone | Phase 09 (home page live) |
| Authentication | `/login`, `/register`, `/register/check-email`, `/confirm-email`, `/forgot-password`, `/reset-password` | Everyone | Phase 03 |
| Attendee portal | `/app/...` | Any signed-in user | Phase 09 |
| Organizer portal | `/organizer/...` | `events.create` or `events.read_own` | Phase 10 (AI pages 13–17) |
| Admin portal | `/admin/...` | Any staff permission; each page needs its own | Phase 11 |
| Account | `/me` | Any signed-in user | Phase 03 |

The three portals, their pages and the permission each page needs are data in `src/app/navigation.ts`. The same
data builds the routes, the sidebar, the portal switcher and the breadcrumbs, so a page cannot appear in the
navigation without its guard. Pages that later phases build show a "This page is built in Phase NN" placeholder,
never sample data.

Guards (UI convenience only; the API enforces every permission):

1. `ProtectedRoute`: no session → `/login?returnTo=<path>`.
2. `RequirePermissions` per portal and per page: missing permission → the 403 page at the same URL.
3. Unknown URL → 404 page. A render error → the route error page.

After sign-in the user goes to `returnTo` if given, otherwise to `/portal`, which redirects to the home portal:
staff → `/admin`, organizer → `/organizer`, everyone else → `/app`.

### Code splitting

Every page and layout is a lazy chunk (`src/app/lazy-page.ts`); vendors are split into `react`, `radix`, `forms`
and `vendor` chunks. After a successful sign-in the portal chunks are prefetched. No chunk may exceed 500 kB
(Vite's warning limit). `/dev/ui` is imported only under `import.meta.env.DEV`, so production builds leave it out.

### Security in the browser

The production build ships a strict Content Security Policy and the host must send the matching headers
([SECURITY.md §10](SECURITY.md#10-content-security-policy-and-security-headers)). The access token stays in memory,
and the refresh token is an HttpOnly cookie the browser script cannot read.
