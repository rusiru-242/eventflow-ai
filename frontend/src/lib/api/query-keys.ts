import type { ApprovalRequestStatus, BookingStatus, EventStatus, PageParams, RegistrationStatus } from '@/lib/api/types'

export interface MyEventsParams extends PageParams {
  status?: EventStatus
  sort?: string
}

export interface PublicEventsParams extends PageParams {
  q?: string
  category?: string
  from?: string
  to?: string
  sort?: string
}

export interface AttendeesParams extends PageParams {
  q?: string
  status?: RegistrationStatus
}

export interface VenuesParams extends PageParams {
  city?: string
  minCapacity?: number
  /** Feature codes; a venue must have all of them. */
  features?: string[]
  active?: boolean
  sort?: string
}

export interface VenueSearchParams extends PageParams {
  /** UTC window the venue must be free for (at most 31 days). */
  from: string
  to: string
  minCapacity?: number
  features?: string[]
  city?: string
  sort?: string
}

export interface ReservationsParams extends PageParams {
  venueId?: string
  from?: string
  to?: string
  status?: BookingStatus
}

export interface EquipmentParams extends PageParams {
  category?: string
  /** Search in name and SKU. */
  q?: string
  active?: boolean
  serialized?: boolean
  sort?: string
}

export interface AllocationsParams extends PageParams {
  equipmentId?: string
  /** Give both or neither (UTC, at most 92 days apart). */
  from?: string
  to?: string
  status?: BookingStatus
}

export interface ApprovalsParams extends PageParams {
  status?: ApprovalRequestStatus
  /** True (the default): only requests the caller may decide. False needs approvals.override and shows all. */
  mine?: boolean
}

export interface NotificationsParams extends PageParams {
  /** Only unread notifications. */
  unread?: boolean
}

/** One line of a batch availability check: an item and the quantity wanted. */
export interface AvailabilityItem {
  equipmentId: string
  quantity: number
}

/**
 * Every query key of the event, registration, ticket and check-in hooks. Keys are hierarchical, so a mutation
 * can invalidate a whole branch (`queryKeys.me.all` covers the caller's registrations, tickets and waitlist).
 * They do not start with `['me']`, the profile query of the auth feature, so neither invalidates the other.
 *
 * Invalidation rules (see the mutation hooks):
 * - event created / deleted        → events.mine
 * - event updated                  → events.detail (set), events.mine, publicEvents.all
 * - event transition               → events.detail (set), events.history, events.mine, publicEvents.all, events.attendees
 * - ticket type changed            → events.ticketTypes, publicEvents.all
 * - registered / cancelled         → me.all, publicEvents.all (seats left), events.attendees of that event
 * - waitlist joined / left         → me.waitlist, publicEvents.all
 * - ticket checked in              → events.attendees of that event
 * - venue created / updated / deleted / manager → venues.all (set detail), venues.search
 * - feature changed                → venueFeatures, venues.all
 * - block added / removed          → venues.blocks, venues.availability, venues.search of that venue
 * - reservation held / confirmed / released / extended
 *                                  → events.reservations, reservations.all, venues.availability, venues.search
 * - equipment category changed     → equipmentCategories, equipment.listAll
 * - equipment created / updated / deleted / stock adjusted / unit changed
 *                                  → equipment.detail (set or removed), equipment.listAll, equipment.units,
 *                                    equipment.availabilityAll, shortages
 * - allocation held / confirmed / released / extended
 *                                  → events.allocations, allocations.all, equipment.availabilityAll, shortages
 * - movement recorded              → allocations.movements, equipment.detail of the item, equipment.units,
 *                                    equipment.availabilityAll (a loss or damage changes capacity), shortages
 * - budget created / limit changed / item added, changed or removed / suggestions accepted
 *                                  → budgets.detail (set when the answer is the budget), budgets.evaluation,
 *                                    budgets.suggestions
 * - expense recorded               → budgets.detail, budgets.expenses
 * - budget rule created / changed  → budgetRules, budgets.all (every evaluation can change)
 * - approval policy created / changed → approvalPolicies
 * - submitted for approval         → events.detail, events.history, events.mine, approvals.all, budgets.detail,
 *                                    events.reservations, events.allocations (holds were extended)
 * - decision recorded              → approvals.all, events.detail, events.history, events.mine
 * - event scheduled                → events.detail, events.history, events.mine, publicEvents.all, budgets.detail
 * - notification read / all read   → notifications.all (lists and unread count), dashboard
 * - live notificationCreated       → notifications.all, dashboard, me.all (a promotion or cancellation changed them)
 * - live unreadCountChanged        → notifications.unread (set)
 * - preferences saved              → notificationPreferences (set)
 * - any mutation while an event workspace is open → events.readiness of that event, organizerDashboard
 *                                    (useReadinessFollowsMutations: readiness depends on venue, resources,
 *                                    budget, approvals and tickets, so every change can move it)
 * - planning request saved         → events.planningRequests
 */
export const queryKeys = {
  categories: ['event-categories'] as const,
  events: {
    all: ['events'] as const,
    mineAll: ['events', 'mine'] as const,
    mine: (params: MyEventsParams = {}) => ['events', 'mine', params] as const,
    detail: (id: string) => ['events', 'detail', id] as const,
    history: (id: string) => ['events', 'history', id] as const,
    ticketTypes: (id: string) => ['events', 'ticket-types', id] as const,
    attendeesAll: (id: string) => ['events', 'attendees', id] as const,
    attendees: (id: string, params: AttendeesParams = {}) => ['events', 'attendees', id, params] as const,
    readiness: (id: string) => ['events', 'readiness', id] as const,
    planningRequests: (id: string) => ['events', 'planning-requests', id] as const,
  },
  venueShortlist: (eventId: string, params: Record<string, unknown>) => ['venue-shortlist', eventId, params] as const,
  resourceProposal: (eventId: string, params: Record<string, unknown>) =>
    ['resource-proposal', eventId, params] as const,
  budgetCheck: (eventId: string, source: string) => ['budget-check', eventId, source] as const,
  aiWorkflow: (eventId: string) => ['ai-workflow', eventId] as const,
  approvalAssistance: (id: string) => ['approval-assistance', id] as const,
  organizerDashboard: ['organizer', 'dashboard'] as const,
  aiRuns: {
    all: ['ai-runs'] as const,
    list: (params: Record<string, unknown>) => ['ai-runs', 'list', params] as const,
    detail: (id: string) => ['ai-runs', 'detail', id] as const,
  },
  publicEvents: {
    all: ['public-events'] as const,
    list: (params: PublicEventsParams = {}) => ['public-events', 'list', params] as const,
    detail: (slug: string) => ['public-events', 'detail', slug] as const,
  },
  me: {
    all: ['my-attendance'] as const,
    registrations: (params: PageParams = {}) => ['my-attendance', 'registrations', params] as const,
    tickets: (params: PageParams = {}) => ['my-attendance', 'tickets', params] as const,
    ticket: (ticketId: string) => ['my-attendance', 'ticket', ticketId] as const,
    waitlistAll: ['my-attendance', 'waitlist'] as const,
    waitlist: (params: PageParams = {}) => ['my-attendance', 'waitlist', params] as const,
  },
  venueFeatures: ['venue-features'] as const,
  venues: {
    all: ['venues'] as const,
    listAll: ['venues', 'list'] as const,
    list: (params: VenuesParams = {}) => ['venues', 'list', params] as const,
    detail: (id: string) => ['venues', 'detail', id] as const,
    searchAll: ['venues', 'search'] as const,
    search: (params: VenueSearchParams) => ['venues', 'search', params] as const,
    availabilityAll: (id: string) => ['venues', 'availability', id] as const,
    availability: (id: string, from: string, to: string) => ['venues', 'availability', id, from, to] as const,
    blocksAll: (id: string) => ['venues', 'blocks', id] as const,
    blocks: (id: string, from?: string, to?: string) => ['venues', 'blocks', id, from ?? null, to ?? null] as const,
  },
  reservations: {
    all: ['reservations'] as const,
    list: (params: ReservationsParams = {}) => ['reservations', 'list', params] as const,
    forEvent: (eventId: string) => ['events', 'reservations', eventId] as const,
  },
  equipmentCategories: ['equipment-categories'] as const,
  equipment: {
    all: ['equipment'] as const,
    listAll: ['equipment', 'list'] as const,
    list: (params: EquipmentParams = {}) => ['equipment', 'list', params] as const,
    detail: (id: string) => ['equipment', 'detail', id] as const,
    units: (id: string) => ['equipment', 'units', id] as const,
    /** Every availability answer (single items and batches): any allocation change can move them. */
    availabilityAll: ['equipment', 'availability'] as const,
    availability: (id: string, from: string, to: string, qty: number) =>
      ['equipment', 'availability', 'item', id, from, to, qty] as const,
    batchAvailability: (from: string, to: string, items: AvailabilityItem[]) =>
      ['equipment', 'availability', 'batch', from, to, items] as const,
  },
  allocations: {
    all: ['allocations'] as const,
    list: (params: AllocationsParams = {}) => ['allocations', 'list', params] as const,
    forEvent: (eventId: string) => ['events', 'allocations', eventId] as const,
    movements: (allocationId: string) => ['allocations', 'movements', allocationId] as const,
  },
  shortages: (from: string, to: string) => ['resources', 'shortages', from, to] as const,
  shortagesAll: ['resources', 'shortages'] as const,
  budgets: {
    all: ['budgets'] as const,
    detail: (eventId: string) => ['budgets', 'detail', eventId] as const,
    evaluation: (eventId: string) => ['budgets', 'evaluation', eventId] as const,
    suggestions: (eventId: string) => ['budgets', 'suggestions', eventId] as const,
    expensesAll: (eventId: string) => ['budgets', 'expenses', eventId] as const,
    expenses: (eventId: string, params: PageParams = {}) => ['budgets', 'expenses', eventId, params] as const,
  },
  budgetRules: ['budget-rules'] as const,
  approvalPolicies: ['approval-policies'] as const,
  approvals: {
    all: ['approvals'] as const,
    list: (params: ApprovalsParams = {}) => ['approvals', 'list', params] as const,
    detail: (id: string) => ['approvals', 'detail', id] as const,
  },
  tickets: {
    qr: (ticketId: string) => ['tickets', 'qr', ticketId] as const,
  },
  eventApprovals: (eventId: string) => ['events', 'approvals', eventId] as const,
  notifications: {
    all: ['notifications'] as const,
    list: (params: NotificationsParams = {}) => ['notifications', 'list', params] as const,
    unread: ['notifications', 'unread'] as const,
  },
  notificationPreferences: ['notification-preferences'] as const,
  dashboard: ['dashboard'] as const,
} as const
