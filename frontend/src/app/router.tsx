import { createElement } from 'react'
import { createBrowserRouter, type RouteObject } from 'react-router-dom'
import { HomePortalRedirect, RequirePermissions } from '@/app/guards'
import { lazyPage } from '@/app/lazy-page'
import { PORTALS, type Portal } from '@/app/navigation'
import { RouteModules as M } from '@/app/route-modules'
import { ProtectedRoute } from '@/features/auth/protected-route'
import { RootLayout } from '@/layouts/root-layout'
// The error pages are small and needed by the guards, so they ship with the main chunk.
import { NotFoundPage, RouteErrorPage } from '@/pages/error-pages'

/** Routes of one portal, generated from its page list (docs/UI_DESIGN_SYSTEM.md: "Add a page"). */
function portalRoute(portal: Portal): RouteObject {
  return {
    path: portal.basePath,
    handle: { crumb: portal.label },
    element: (
      <RequirePermissions anyOf={portal.access}>
        <M.PortalLayout portal={portal.id} />
      </RequirePermissions>
    ),
    children: portal.pages.map((page) => ({
      ...(page.path ? { path: page.path } : { index: true }),
      handle: { crumb: page.title },
      element: (
        <RequirePermissions anyOf={page.permissions}>
          <M.PortalPlaceholderPage page={page} />
        </RequirePermissions>
      ),
    })),
  }
}

const publicPlaceholders: RouteObject[] = [
  { path: 'events', element: <M.PublicPlaceholderPage title="Events" phase={9} /> },
  { path: 'events/:slug', element: <M.PublicPlaceholderPage title="Event" phase={9} /> },
  { path: 'features', element: <M.PublicPlaceholderPage title="Features" phase={9} /> },
  { path: 'about', element: <M.PublicPlaceholderPage title="About" phase={9} /> },
  { path: 'contact', element: <M.PublicPlaceholderPage title="Contact" phase={9} /> },
]

/** The developer UI page exists only in development builds; this branch is removed from production bundles. */
const devRoutes: RouteObject[] = import.meta.env.DEV
  ? [
      {
        path: '/dev/ui',
        element: createElement(lazyPage(() => import('@/dev/ui-page').then((m) => ({ default: m.DevUiPage })))),
      },
    ]
  : []

export const routes: RouteObject[] = [
  {
    element: <RootLayout />,
    errorElement: <RouteErrorPage />,
    children: [
      {
        element: <M.PublicLayout />,
        children: [{ index: true, element: <M.HomePage /> }, ...publicPlaceholders],
      },
      { path: '/login', element: <M.LoginPage /> },
      { path: '/register', element: <M.RegisterPage /> },
      { path: '/register/check-email', element: <M.CheckEmailPage /> },
      { path: '/confirm-email', element: <M.ConfirmEmailPage /> },
      { path: '/forgot-password', element: <M.ForgotPasswordPage /> },
      { path: '/reset-password', element: <M.ResetPasswordPage /> },
      {
        element: <ProtectedRoute />,
        children: [
          { path: '/portal', element: <HomePortalRedirect /> },
          {
            element: <M.PortalLayout portal="auto" />,
            children: [{ path: '/me', handle: { crumb: 'My account' }, element: <M.MePage /> }],
          },
          portalRoute(PORTALS.attendee),
          portalRoute(PORTALS.organizer),
          portalRoute(PORTALS.admin),
        ],
      },
      ...devRoutes,
      { path: '*', element: <NotFoundPage /> },
    ],
  },
]

export const router = createBrowserRouter(routes)
