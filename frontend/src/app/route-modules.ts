import { lazyPage } from '@/app/lazy-page'

/**
 * Every routed page and layout, loaded on demand (one chunk each). Kept apart from the route table so other
 * modules (the login page's prefetch, the test setup) can preload chunks without importing the router.
 */
export const RouteModules = {
  PublicLayout: lazyPage(() => import('@/layouts/public-layout').then((m) => ({ default: m.PublicLayout }))),
  PortalLayout: lazyPage(() => import('@/layouts/portal-layout').then((m) => ({ default: m.PortalLayout }))),
  HomePage: lazyPage(() => import('@/features/system/home-page').then((m) => ({ default: m.HomePage }))),
  LoginPage: lazyPage(() => import('@/features/auth/login-page').then((m) => ({ default: m.LoginPage }))),
  RegisterPage: lazyPage(() => import('@/features/auth/register-page').then((m) => ({ default: m.RegisterPage }))),
  CheckEmailPage: lazyPage(() =>
    import('@/features/auth/check-email-page').then((m) => ({ default: m.CheckEmailPage })),
  ),
  ConfirmEmailPage: lazyPage(() =>
    import('@/features/auth/confirm-email-page').then((m) => ({ default: m.ConfirmEmailPage })),
  ),
  ForgotPasswordPage: lazyPage(() =>
    import('@/features/auth/forgot-password-page').then((m) => ({ default: m.ForgotPasswordPage })),
  ),
  ResetPasswordPage: lazyPage(() =>
    import('@/features/auth/reset-password-page').then((m) => ({ default: m.ResetPasswordPage })),
  ),
  MePage: lazyPage(() => import('@/features/auth/me-page').then((m) => ({ default: m.MePage }))),
  PortalPlaceholderPage: lazyPage(() =>
    import('@/pages/placeholder-page').then((m) => ({ default: m.PortalPlaceholderPage })),
  ),
  PublicPlaceholderPage: lazyPage(() =>
    import('@/pages/placeholder-page').then((m) => ({ default: m.PublicPlaceholderPage })),
  ),
}

/** After sign-in: fetch the portal shell and page chunks while the redirect runs. */
export function preloadPortalChunks(): Promise<unknown> {
  return Promise.all([RouteModules.PortalLayout.preload(), RouteModules.PortalPlaceholderPage.preload()])
}

/** Loads every chunk (tests render synchronously after this). */
export function preloadAllRoutes(): Promise<unknown> {
  return Promise.all(Object.values(RouteModules).map((module) => module.preload()))
}
