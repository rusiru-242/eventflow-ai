import type { EventStatus, PageParams, RegistrationStatus } from '@/lib/api/types'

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
  tickets: {
    qr: (ticketId: string) => ['tickets', 'qr', ticketId] as const,
  },
} as const
