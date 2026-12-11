/**
 * The six system roles and their permissions, exactly as in docs/DATABASE_DESIGN.md §7. roles.test.ts parses
 * the document and fails if this fixture drifts from it. No imports: the Vitest tests and the Playwright tests
 * (e2e/) both use it.
 */
export const ROLE_PERMISSIONS = {
  Attendee: ['registrations.create', 'registrations.manage_own'],
  EventOrganizer: [
    'events.create',
    'events.read_own',
    'events.update_own',
    'events.publish_own',
    'events.cancel_own',
    'planning.submit_own',
    'proposals.read_own',
    'proposals.execute_own',
    'registrations.create',
    'registrations.manage_own',
    'attendees.read_own_events',
    'checkin.perform_own_events',
    'budgets.manage_own',
    'venues.read',
    'equipment.read',
  ],
  VenueManager: [
    'registrations.create',
    'registrations.manage_own',
    'checkin.perform_any',
    'venues.read',
    'venues.manage',
    'reservations.read_any',
    'reservations.confirm',
  ],
  ResourceManager: [
    'registrations.create',
    'registrations.manage_own',
    'equipment.read',
    'equipment.manage',
    'movements.record',
    'allocations.read_any',
    'allocations.confirm',
  ],
  EventApprover: [
    'events.read_any',
    'proposals.read_any',
    'proposals.execute_any',
    'registrations.create',
    'registrations.manage_own',
    'budgets.read_any',
    'venues.read',
    'reservations.read_any',
    'equipment.read',
    'allocations.read_any',
    'approvals.decide_assigned',
  ],
  SystemAdministrator: [
    'events.create',
    'events.read_own',
    'events.update_own',
    'events.publish_own',
    'events.cancel_own',
    'events.read_any',
    'events.update_any',
    'event_categories.manage',
    'planning.submit_own',
    'proposals.read_own',
    'proposals.read_any',
    'proposals.execute_own',
    'proposals.execute_any',
    'registrations.create',
    'registrations.manage_own',
    'attendees.read_own_events',
    'attendees.read_any',
    'checkin.perform_own_events',
    'checkin.perform_any',
    'budgets.manage_own',
    'budgets.read_any',
    'budgets.manage_any',
    'budget_rules.manage',
    'venues.read',
    'venues.manage',
    'reservations.read_any',
    'reservations.confirm',
    'equipment.read',
    'equipment.manage',
    'movements.record',
    'allocations.read_any',
    'allocations.confirm',
    'approvals.decide_assigned',
    'approvals.override',
    'approval_policies.manage',
    'users.manage',
    'roles.manage',
    'settings.manage',
    'audit.read',
    'ai.monitor',
    'contact_messages.manage',
  ],
} as const satisfies Record<string, readonly string[]>

export type RoleName = keyof typeof ROLE_PERMISSIONS

export const ROLE_NAMES = Object.keys(ROLE_PERMISSIONS) as RoleName[]

export interface RoleUser {
  id: string
  email: string
  firstName: string
  lastName: string
  timeZone: string
  roles: string[]
  permissions: string[]
}

/** A /api/v1/me body for a test user holding `role`. */
export function meFor(role: RoleName): RoleUser {
  return {
    id: `7d1f2c3a-0000-4000-8000-00000000000${String(ROLE_NAMES.indexOf(role))}`,
    email: `${role.toLowerCase()}@example.test`,
    firstName: role,
    lastName: 'Tester',
    timeZone: 'Asia/Colombo',
    roles: [role],
    permissions: [...ROLE_PERMISSIONS[role]],
  }
}
