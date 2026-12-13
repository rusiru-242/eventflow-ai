import type { RoleName } from '../src/test/role-permissions.ts'

/** What each role must see after signing in, derived by hand from DATABASE_DESIGN §7. */
export const EXPECTED_LANDING: Record<RoleName, { path: string; navLabel: string; nav: string[] }> = {
  Attendee: {
    path: '/app',
    navLabel: 'Attendee navigation',
    nav: ['Dashboard', 'Discover', 'Registrations', 'Tickets', 'Notifications', 'Profile'],
  },
  EventOrganizer: {
    path: '/organizer',
    navLabel: 'Organizer navigation',
    nav: ['Dashboard', 'My events', 'New event', 'Notifications', 'Profile'],
  },
  VenueManager: { path: '/admin/venues', navLabel: 'Admin navigation', nav: ['Overview', 'Venues'] },
  ResourceManager: { path: '/admin/resources', navLabel: 'Admin navigation', nav: ['Overview', 'Resources'] },
  EventApprover: {
    path: '/admin/approvals',
    navLabel: 'Admin navigation',
    nav: ['Overview', 'Events', 'Venues', 'Resources', 'Budgets', 'Approvals'],
  },
  SystemAdministrator: {
    path: '/admin',
    navLabel: 'Admin navigation',
    nav: [
      'Overview',
      'Users',
      'Roles',
      'Events',
      'Venues',
      'Resources',
      'Budgets',
      'Approvals',
      'AI workflows',
      'Audit logs',
      'Messages',
      'Settings',
    ],
  },
}
