import type { BookingStatus, EventStatus, PageParams, RegistrationStatus } from '@/lib/api/types'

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
  tickets: {
    qr: (ticketId: string) => ['tickets', 'qr', ticketId] as const,
  },
} as const
