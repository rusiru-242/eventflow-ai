import type { LucideIcon } from 'lucide-react'
import {
  Bell,
  Bot,
  Building2,
  CalendarCheck,
  CalendarDays,
  CalendarPlus,
  ClipboardCheck,
  Compass,
  Gauge,
  Inbox,
  KeyRound,
  LayoutDashboard,
  Package,
  ScrollText,
  Settings,
  Ticket,
  UserRound,
  Users,
  Wallet,
} from 'lucide-react'
import type { PhaseNumber } from '@/app/phases'
import { hasAnyPermission, type PermissionSet } from '@/lib/permissions'

/**
 * One page of a portal. The route table, the sidebar and the route guards are all generated from this list,
 * so a page's permission is declared exactly once.
 */
export interface PortalPage {
  /** Path relative to the portal base ('' = the portal's index page). */
  path: string
  title: string
  description?: string
  /** The user needs at least one of these permissions (none = anyone who can open the portal). */
  permissions?: readonly string[]
  /** The phase that builds the page (placeholder until then). */
  phase: PhaseNumber
  /** For AI-assisted pages: the phase that adds the AI agent. */
  aiPhase?: PhaseNumber
  /** Present when the page appears in the sidebar. */
  nav?: { label: string; icon: LucideIcon }
}

export type PortalId = 'attendee' | 'organizer' | 'admin'

export interface Portal {
  id: PortalId
  label: string
  basePath: string
  /** Who may open the portal at all (none = any signed-in user). */
  access?: readonly string[]
  pages: readonly PortalPage[]
}

const ORGANIZER_ACCESS = ['events.create', 'events.read_own'] as const

const attendeePages: PortalPage[] = [
  { path: '', title: 'Dashboard', phase: 9, nav: { label: 'Dashboard', icon: LayoutDashboard } },
  {
    path: 'discover',
    title: 'Discover events',
    permissions: ['registrations.create'],
    phase: 9,
    nav: { label: 'Discover', icon: Compass },
  },
  {
    path: 'registrations',
    title: 'My registrations',
    permissions: ['registrations.manage_own'],
    phase: 9,
    nav: { label: 'Registrations', icon: CalendarCheck },
  },
  {
    path: 'tickets',
    title: 'My tickets',
    permissions: ['registrations.manage_own'],
    phase: 9,
    nav: { label: 'Tickets', icon: Ticket },
  },
  { path: 'tickets/:id', title: 'Ticket', permissions: ['registrations.manage_own'], phase: 9 },
  { path: 'notifications', title: 'Notifications', phase: 9, nav: { label: 'Notifications', icon: Bell } },
  { path: 'profile', title: 'Profile', phase: 9, nav: { label: 'Profile', icon: UserRound } },
]

const organizerPages: PortalPage[] = [
  { path: '', title: 'Organizer dashboard', phase: 10, nav: { label: 'Dashboard', icon: LayoutDashboard } },
  {
    path: 'events',
    title: 'My events',
    permissions: ['events.read_own'],
    phase: 10,
    nav: { label: 'My events', icon: CalendarDays },
  },
  {
    path: 'events/new',
    title: 'New event',
    permissions: ['events.create'],
    phase: 10,
    nav: { label: 'New event', icon: CalendarPlus },
  },
  { path: 'events/:id', title: 'Event', permissions: ['events.read_own'], phase: 10 },
  { path: 'events/:id/tickets', title: 'Tickets', permissions: ['events.read_own'], phase: 10 },
  {
    path: 'events/:id/planning',
    title: 'AI planning',
    description: 'Describe the event and let the planning agent draft a proposal.',
    permissions: ['planning.submit_own'],
    phase: 10,
    aiPhase: 13,
  },
  {
    path: 'events/:id/find-venue',
    title: 'Find venue',
    description: 'Shortlist venues for the event, rule-based or improved by the venue agent.',
    permissions: ['planning.submit_own'],
    phase: 10,
  },
  {
    path: 'events/:id/find-equipment',
    title: 'Find equipment',
    description: 'List the equipment the event needs, rule-based or improved by the resource agent.',
    permissions: ['planning.submit_own'],
    phase: 10,
  },
  {
    path: 'events/:id/budget-check',
    title: 'Budget check',
    description: 'See which budget rules fail, why, and apply a suggested fix yourself.',
    permissions: ['budgets.manage_own', 'budgets.read_any'],
    phase: 17,
  },
  {
    path: 'events/:id/ai-setup',
    title: 'AI-assisted setup',
    description: 'A guided plan, venue, equipment and budget setup where every step stays yours.',
    permissions: ['planning.submit_own'],
    phase: 17,
  },
  {
    path: 'events/:id/proposal',
    title: 'AI proposal',
    description: 'Review, compare and execute the proposal the agents prepared.',
    permissions: ['proposals.read_own'],
    phase: 10,
    aiPhase: 17,
  },
  {
    path: 'events/:id/venues',
    title: 'Venues',
    permissions: ['venues.read'],
    phase: 10,
    aiPhase: 14,
  },
  {
    path: 'events/:id/resources',
    title: 'Resources',
    permissions: ['equipment.read'],
    phase: 10,
    aiPhase: 15,
  },
  {
    path: 'events/:id/budget',
    title: 'Budget',
    permissions: ['budgets.manage_own'],
    phase: 10,
    aiPhase: 16,
  },
  { path: 'events/:id/approvals', title: 'Approvals', permissions: ['events.read_own'], phase: 10 },
  {
    path: 'events/:id/attendees',
    title: 'Attendees',
    permissions: ['attendees.read_own_events'],
    phase: 10,
  },
  { path: 'notifications', title: 'Notifications', phase: 10, nav: { label: 'Notifications', icon: Bell } },
  { path: 'profile', title: 'Profile', phase: 10, nav: { label: 'Profile', icon: UserRound } },
]

const adminPages: PortalPage[] = [
  {
    path: 'users',
    title: 'Users',
    permissions: ['users.manage'],
    phase: 11,
    nav: { label: 'Users', icon: Users },
  },
  { path: 'users/:id', title: 'User', permissions: ['users.manage'], phase: 11 },
  {
    path: 'roles',
    title: 'Roles & permissions',
    permissions: ['roles.manage'],
    phase: 11,
    nav: { label: 'Roles', icon: KeyRound },
  },
  {
    path: 'events',
    title: 'All events',
    permissions: ['events.read_any', 'events.update_any', 'event_categories.manage'],
    phase: 11,
    nav: { label: 'Events', icon: CalendarDays },
  },
  { path: 'events/:id', title: 'Event', permissions: ['events.read_any', 'events.update_any'], phase: 11 },
  {
    path: 'venues',
    title: 'Venues & reservations',
    permissions: ['venues.manage', 'reservations.read_any', 'reservations.confirm'],
    phase: 11,
    nav: { label: 'Venues', icon: Building2 },
  },
  {
    path: 'venues/reservations',
    title: 'Reservation calendar',
    permissions: ['reservations.read_any', 'reservations.confirm'],
    phase: 11,
  },
  { path: 'venues/new', title: 'New venue', permissions: ['venues.manage'], phase: 11 },
  { path: 'venues/:id', title: 'Venue', permissions: ['venues.manage', 'reservations.read_any'], phase: 11 },
  {
    path: 'resources',
    title: 'Equipment & allocations',
    permissions: ['equipment.manage', 'movements.record', 'allocations.read_any', 'allocations.confirm'],
    phase: 11,
    nav: { label: 'Resources', icon: Package },
  },
  {
    path: 'resources/allocations',
    title: 'Allocations',
    permissions: ['allocations.read_any', 'allocations.confirm', 'movements.record'],
    phase: 11,
  },
  { path: 'resources/shortages', title: 'Shortages', permissions: ['allocations.read_any'], phase: 11 },
  {
    path: 'resources/:id',
    title: 'Equipment',
    permissions: ['equipment.manage', 'movements.record', 'allocations.read_any', 'allocations.confirm'],
    phase: 11,
  },
  {
    path: 'budgets',
    title: 'Budgets & rules',
    permissions: ['budgets.read_any', 'budgets.manage_any', 'budget_rules.manage'],
    phase: 11,
    nav: { label: 'Budgets', icon: Wallet },
  },
  {
    path: 'approvals',
    title: 'Approvals',
    permissions: ['approvals.decide_assigned', 'approvals.override', 'approval_policies.manage'],
    phase: 11,
    nav: { label: 'Approvals', icon: ClipboardCheck },
  },
  {
    path: 'approvals/:id',
    title: 'Approval request',
    permissions: ['approvals.decide_assigned', 'approvals.override'],
    phase: 11,
  },
  { path: 'approvals/policies', title: 'Approval policies', permissions: ['approval_policies.manage'], phase: 11 },
  {
    path: 'ai-workflows',
    title: 'AI workflows',
    description: 'Monitor agent runs, steps and tool calls.',
    permissions: ['ai.monitor'],
    phase: 13,
    nav: { label: 'AI workflows', icon: Bot },
  },
  { path: 'ai-workflows/:id', title: 'AI run', permissions: ['ai.monitor', 'proposals.read_any'], phase: 13 },
  {
    path: 'audit-logs',
    title: 'Audit logs',
    permissions: ['audit.read'],
    phase: 11,
    nav: { label: 'Audit logs', icon: ScrollText },
  },
  {
    path: 'contact-messages',
    title: 'Contact messages',
    permissions: ['contact_messages.manage'],
    phase: 11,
    nav: { label: 'Messages', icon: Inbox },
  },
  {
    path: 'settings',
    title: 'System settings',
    permissions: ['settings.manage'],
    phase: 11,
    nav: { label: 'Settings', icon: Settings },
  },
]

/**
 * Staff permissions: holding any of them opens the admin area. Derived from the admin pages, so a VenueManager
 * (venues.manage, reservations.*) gets in and sees only the venue page. `venues.read` and `equipment.read` are
 * not staff permissions: organizers hold them to plan their own events.
 */
export const STAFF_PERMISSIONS: readonly string[] = [...new Set(adminPages.flatMap((page) => page.permissions ?? []))]

export const PORTALS: Record<PortalId, Portal> = {
  attendee: { id: 'attendee', label: 'Attendee', basePath: '/app', pages: attendeePages },
  organizer: {
    id: 'organizer',
    label: 'Organizer',
    basePath: '/organizer',
    access: ORGANIZER_ACCESS,
    pages: organizerPages,
  },
  admin: {
    id: 'admin',
    label: 'Admin',
    basePath: '/admin',
    access: STAFF_PERMISSIONS,
    pages: [{ path: '', title: 'Overview', phase: 11, nav: { label: 'Overview', icon: Gauge } }, ...adminPages],
  },
}

export const PORTAL_ORDER: readonly PortalId[] = ['attendee', 'organizer', 'admin']

export function canAccessPortal(portal: Portal, granted: PermissionSet): boolean {
  return hasAnyPermission(granted, portal.access)
}

export function accessiblePortals(granted: PermissionSet): Portal[] {
  return PORTAL_ORDER.map((id) => PORTALS[id]).filter((portal) => canAccessPortal(portal, granted))
}

/** Where a user lands after signing in: admin staff → /admin, organizers → /organizer, everyone else → /app. */
export function homePortal(granted: PermissionSet): Portal {
  if (canAccessPortal(PORTALS.admin, granted)) return PORTALS.admin
  if (canAccessPortal(PORTALS.organizer, granted)) return PORTALS.organizer
  return PORTALS.attendee
}

/**
 * The first page after signing in. Staff go to the screen of their main task (docs/UI_DESIGN_SYSTEM.md): approvers to
 * the approval center, venue managers to venues, resource managers to resources, administrators to the overview.
 */
export function homePath(granted: PermissionSet): string {
  const portal = homePortal(granted)
  if (portal.id !== 'admin' || hasAnyPermission(granted, ['users.manage', 'settings.manage'])) return portal.basePath
  if (hasAnyPermission(granted, ['approvals.decide_assigned'])) return `${portal.basePath}/approvals`
  if (hasAnyPermission(granted, ['venues.manage'])) return `${portal.basePath}/venues`
  if (hasAnyPermission(granted, ['equipment.manage'])) return `${portal.basePath}/resources`
  return portal.basePath
}

export function pageHref(portal: Portal, page: PortalPage): string {
  return page.path ? `${portal.basePath}/${page.path}` : portal.basePath
}

/** The sidebar items the user may see in a portal. */
export function visibleNav(portal: Portal, granted: PermissionSet): (PortalPage & { href: string })[] {
  if (!canAccessPortal(portal, granted)) return []
  return portal.pages
    .filter((page) => page.nav && hasAnyPermission(granted, page.permissions))
    .map((page) => ({ ...page, href: pageHref(portal, page) }))
}

/** Public site navigation (Phase 09 builds the pages). */
export const PUBLIC_NAV = [
  { href: '/', label: 'Home' },
  { href: '/events', label: 'Events' },
  { href: '/features', label: 'Features' },
  { href: '/about', label: 'About' },
  { href: '/contact', label: 'Contact' },
] as const
