export const VENUE_TABS = [
  { to: '/admin/venues', label: 'Venues', permissions: ['venues.manage', 'reservations.read_any'] },
  {
    to: '/admin/venues/reservations',
    label: 'Reservation calendar',
    permissions: ['reservations.read_any', 'reservations.confirm'],
  },
] as const

export const RESOURCE_TABS = [
  { to: '/admin/resources', label: 'Equipment', permissions: ['equipment.manage', 'movements.record'] },
  {
    to: '/admin/resources/allocations',
    label: 'Allocations',
    permissions: ['allocations.read_any', 'allocations.confirm'],
  },
  { to: '/admin/resources/shortages', label: 'Shortages', permissions: ['allocations.read_any'] },
] as const

export const APPROVAL_TABS = [
  { to: '/admin/approvals', label: 'Inbox', permissions: ['approvals.decide_assigned', 'approvals.override'] },
  { to: '/admin/approvals/policies', label: 'Policies', permissions: ['approval_policies.manage'] },
] as const
