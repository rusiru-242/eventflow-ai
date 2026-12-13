import { describe, expect, it } from 'vitest'
import { accessiblePortals, homePortal, PORTALS, STAFF_PERMISSIONS, visibleNav } from '@/app/navigation'
import { toPermissionSet } from '@/lib/permissions'
import { ROLE_PERMISSIONS, type RoleName } from '@/test/roles'

const ATTENDEE_NAV = ['Dashboard', 'Discover', 'Registrations', 'Tickets', 'Notifications', 'Profile']
const ORGANIZER_NAV = ['Dashboard', 'My events', 'New event', 'Notifications', 'Profile']
const ALL_ADMIN_NAV = [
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
]

/** What each role must see, derived by hand from DATABASE_DESIGN §7 (not from the code under test). */
const EXPECTED: Record<RoleName, { home: string; portals: string[]; nav: Record<string, string[]> }> = {
  Attendee: { home: '/app', portals: ['/app'], nav: { attendee: ATTENDEE_NAV } },
  EventOrganizer: {
    home: '/organizer',
    portals: ['/app', '/organizer'],
    nav: { attendee: ATTENDEE_NAV, organizer: ORGANIZER_NAV },
  },
  VenueManager: { home: '/admin', portals: ['/app', '/admin'], nav: { admin: ['Overview', 'Venues'] } },
  ResourceManager: { home: '/admin', portals: ['/app', '/admin'], nav: { admin: ['Overview', 'Resources'] } },
  EventApprover: {
    home: '/admin',
    portals: ['/app', '/admin'],
    nav: { admin: ['Overview', 'Events', 'Venues', 'Resources', 'Budgets', 'Approvals'] },
  },
  SystemAdministrator: {
    home: '/admin',
    portals: ['/app', '/organizer', '/admin'],
    nav: { attendee: ATTENDEE_NAV, organizer: ORGANIZER_NAV, admin: ALL_ADMIN_NAV },
  },
}

describe('navigation per role', () => {
  it.each(Object.keys(EXPECTED) as RoleName[])('%s sees exactly its portals and nav items', (role) => {
    const granted = toPermissionSet(ROLE_PERMISSIONS[role])
    const expected = EXPECTED[role]

    expect(homePortal(granted).basePath).toBe(expected.home)
    expect(accessiblePortals(granted).map((portal) => portal.basePath)).toEqual(expected.portals)
    for (const [portalId, labels] of Object.entries(expected.nav)) {
      const portal = PORTALS[portalId as keyof typeof PORTALS]
      expect(
        visibleNav(portal, granted).map((item) => item.nav?.label),
        `${role} / ${portalId}`,
      ).toEqual(labels)
    }
  })

  it('treats a user without roles as an attendee', () => {
    const granted = toPermissionSet([])
    expect(homePortal(granted).basePath).toBe('/app')
    expect(accessiblePortals(granted).map((portal) => portal.id)).toEqual(['attendee'])
  })

  it('keeps venue and equipment reading out of the staff permissions (organizers have them)', () => {
    expect(STAFF_PERMISSIONS).not.toContain('venues.read')
    expect(STAFF_PERMISSIONS).not.toContain('equipment.read')
    expect(STAFF_PERMISSIONS.some((permission) => ROLE_PERMISSIONS.EventOrganizer.includes(permission as never))).toBe(
      false,
    )
  })

  it('gives every portal page a phase and only lists real routes in the nav', () => {
    for (const portal of Object.values(PORTALS)) {
      for (const page of portal.pages) {
        expect(page.phase, `${portal.id}/${page.path}`).toBeGreaterThanOrEqual(5)
        if (page.nav) expect(page.path, `${portal.id}/${page.path}`).not.toContain(':')
      }
    }
  })
})
