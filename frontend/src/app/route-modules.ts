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
  // Public site (Phase 09)
  EventsPage: lazyPage(() => import('@/features/public/events-page').then((m) => ({ default: m.EventsPage }))),
  EventDetailsPage: lazyPage(() =>
    import('@/features/public/event-details-page').then((m) => ({ default: m.EventDetailsPage })),
  ),
  FeaturesPage: lazyPage(() => import('@/features/public/static-pages').then((m) => ({ default: m.FeaturesPage }))),
  AboutPage: lazyPage(() => import('@/features/public/static-pages').then((m) => ({ default: m.AboutPage }))),
  ContactPage: lazyPage(() => import('@/features/public/contact-page').then((m) => ({ default: m.ContactPage }))),
  // Attendee portal (Phase 09)
  DashboardPage: lazyPage(() =>
    import('@/features/attendee/dashboard-page').then((m) => ({ default: m.DashboardPage })),
  ),
  DiscoverPage: lazyPage(() => import('@/features/attendee/discover-page').then((m) => ({ default: m.DiscoverPage }))),
  RegistrationsPage: lazyPage(() =>
    import('@/features/attendee/registrations-page').then((m) => ({ default: m.RegistrationsPage })),
  ),
  TicketsPage: lazyPage(() => import('@/features/tickets/tickets-page').then((m) => ({ default: m.TicketsPage }))),
  TicketPage: lazyPage(() => import('@/features/tickets/ticket-page').then((m) => ({ default: m.TicketPage }))),
  NotificationsPage: lazyPage(() =>
    import('@/features/attendee/notifications-page').then((m) => ({ default: m.NotificationsPage })),
  ),
  ProfilePage: lazyPage(() => import('@/features/attendee/profile-page').then((m) => ({ default: m.ProfilePage }))),
  // Organizer portal (Phase 10)
  OrganizerDashboardPage: lazyPage(() =>
    import('@/features/organizer/dashboard-page').then((m) => ({ default: m.OrganizerDashboardPage })),
  ),
  MyEventsPage: lazyPage(() => import('@/features/organizer/events-page').then((m) => ({ default: m.MyEventsPage }))),
  NewEventPage: lazyPage(() =>
    import('@/features/organizer/new-event-page').then((m) => ({ default: m.NewEventPage })),
  ),
  EventWorkspacePage: lazyPage(() =>
    import('@/features/organizer/event-workspace-page').then((m) => ({ default: m.EventWorkspacePage })),
  ),
  // Staff screens (Phase 11)
  OverviewPage: lazyPage(() => import('@/features/admin/overview-page').then((m) => ({ default: m.OverviewPage }))),
  UsersPage: lazyPage(() => import('@/features/admin/users-page').then((m) => ({ default: m.UsersPage }))),
  UserDetailPage: lazyPage(() =>
    import('@/features/admin/user-detail-page').then((m) => ({ default: m.UserDetailPage })),
  ),
  RolesPage: lazyPage(() => import('@/features/admin/roles-page').then((m) => ({ default: m.RolesPage }))),
  AllEventsPage: lazyPage(() => import('@/features/admin/events-page').then((m) => ({ default: m.AllEventsPage }))),
  AdminEventPage: lazyPage(() =>
    import('@/features/admin/event-detail-page').then((m) => ({ default: m.AdminEventPage })),
  ),
  AdminVenuesPage: lazyPage(() => import('@/features/admin/venues-page').then((m) => ({ default: m.AdminVenuesPage }))),
  ReservationCalendarPage: lazyPage(() =>
    import('@/features/admin/calendar-page').then((m) => ({ default: m.ReservationCalendarPage })),
  ),
  VenuePage: lazyPage(() => import('@/features/admin/venue-page').then((m) => ({ default: m.VenuePage }))),
  ResourcesPage: lazyPage(() => import('@/features/admin/resources-page').then((m) => ({ default: m.ResourcesPage }))),
  AllocationsPage: lazyPage(() =>
    import('@/features/admin/allocations-page').then((m) => ({ default: m.AllocationsPage })),
  ),
  ShortagesPage: lazyPage(() => import('@/features/admin/shortages-page').then((m) => ({ default: m.ShortagesPage }))),
  EquipmentPage: lazyPage(() => import('@/features/admin/equipment-page').then((m) => ({ default: m.EquipmentPage }))),
  BudgetsPage: lazyPage(() => import('@/features/admin/budgets-page').then((m) => ({ default: m.BudgetsPage }))),
  ApprovalsPage: lazyPage(() => import('@/features/admin/approvals-page').then((m) => ({ default: m.ApprovalsPage }))),
  ApprovalPage: lazyPage(() => import('@/features/admin/approval-page').then((m) => ({ default: m.ApprovalPage }))),
  PoliciesPage: lazyPage(() => import('@/features/admin/policies-page').then((m) => ({ default: m.PoliciesPage }))),
  AiRunsPage: lazyPage(() => import('@/features/admin/ai-runs-page').then((m) => ({ default: m.AiRunsPage }))),
  AiRunPage: lazyPage(() => import('@/features/admin/ai-run-page').then((m) => ({ default: m.AiRunPage }))),
  AuditLogsPage: lazyPage(() => import('@/features/admin/audit-page').then((m) => ({ default: m.AuditLogsPage }))),
  SettingsPage: lazyPage(() => import('@/features/admin/settings-page').then((m) => ({ default: m.SettingsPage }))),
  ContactMessagesPage: lazyPage(() =>
    import('@/features/admin/contact-page').then((m) => ({ default: m.ContactMessagesPage })),
  ),
}

/** The built pages of each portal, by page path; the others are still placeholders (see navigation.ts). */
export const PORTAL_PAGES: Partial<Record<string, (typeof RouteModules)['DashboardPage']>> = {
  'attendee:': RouteModules.DashboardPage,
  'attendee:discover': RouteModules.DiscoverPage,
  'attendee:registrations': RouteModules.RegistrationsPage,
  'attendee:tickets': RouteModules.TicketsPage,
  'attendee:tickets/:id': RouteModules.TicketPage,
  'attendee:notifications': RouteModules.NotificationsPage,
  'attendee:profile': RouteModules.ProfilePage,
  'organizer:': RouteModules.OrganizerDashboardPage,
  'organizer:events': RouteModules.MyEventsPage,
  'organizer:events/new': RouteModules.NewEventPage,
  ...Object.fromEntries(
    [
      '',
      '/tickets',
      '/venues',
      '/resources',
      '/budget',
      '/approvals',
      '/attendees',
      '/planning',
      '/find-venue',
      '/find-equipment',
      '/budget-check',
      '/ai-setup',
      '/proposal',
    ].map((tab) => [`organizer:events/:id${tab}`, RouteModules.EventWorkspacePage]),
  ),
  'organizer:notifications': RouteModules.NotificationsPage,
  'organizer:profile': RouteModules.ProfilePage,
  'admin:': RouteModules.OverviewPage,
  'admin:users': RouteModules.UsersPage,
  'admin:users/:id': RouteModules.UserDetailPage,
  'admin:roles': RouteModules.RolesPage,
  'admin:events': RouteModules.AllEventsPage,
  'admin:events/:id': RouteModules.AdminEventPage,
  'admin:venues': RouteModules.AdminVenuesPage,
  'admin:venues/reservations': RouteModules.ReservationCalendarPage,
  'admin:resources': RouteModules.ResourcesPage,
  'admin:resources/allocations': RouteModules.AllocationsPage,
  'admin:resources/shortages': RouteModules.ShortagesPage,
  'admin:resources/:id': RouteModules.EquipmentPage,
  'admin:budgets': RouteModules.BudgetsPage,
  'admin:approvals': RouteModules.ApprovalsPage,
  'admin:approvals/:id': RouteModules.ApprovalPage,
  'admin:approvals/policies': RouteModules.PoliciesPage,
  'admin:ai-workflows': RouteModules.AiRunsPage,
  'admin:ai-workflows/:id': RouteModules.AiRunPage,
  'admin:audit-logs': RouteModules.AuditLogsPage,
  'admin:settings': RouteModules.SettingsPage,
  'admin:contact-messages': RouteModules.ContactMessagesPage,
  'admin:venues/new': RouteModules.VenuePage,
  'admin:venues/:id': RouteModules.VenuePage,
}

/** After sign-in: fetch the portal shell and page chunks while the redirect runs. */
export function preloadPortalChunks(): Promise<unknown> {
  return Promise.all([
    RouteModules.PortalLayout.preload(),
    RouteModules.PortalPlaceholderPage.preload(),
    RouteModules.DashboardPage.preload(),
  ])
}

/** Loads every chunk (tests render synchronously after this). */
export function preloadAllRoutes(): Promise<unknown> {
  return Promise.all(Object.values(RouteModules).map((module) => module.preload()))
}
