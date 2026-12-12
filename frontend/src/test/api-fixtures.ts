import type { EventResponse, Registration, TicketType } from '@/lib/api/types'

/** Response bodies shaped exactly like the generated API types (no data is shown in the UI from these). */
export function eventFixture(overrides: Partial<EventResponse> = {}): EventResponse {
  return {
    id: 'e1',
    title: 'Harbour Jazz Night',
    slug: 'harbour-jazz-night',
    description: null,
    status: 'Draft',
    category: { id: 'c1', name: 'Concert', slug: 'concert' },
    organizerId: 'u1',
    startsAt: '2027-03-01T13:30:00Z',
    endsAt: '2027-03-01T17:30:00Z',
    timeZone: 'Asia/Colombo',
    expectedAttendance: 100,
    visibility: 'Public',
    publishedAt: null,
    cancelledAt: null,
    cancellationReason: null,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    availableTransitions: ['Cancelled'],
    version: '41',
    ...overrides,
  }
}

export function ticketTypeFixture(overrides: Partial<TicketType> = {}): TicketType {
  return {
    id: 't1',
    eventId: 'e1',
    name: 'General',
    price: '1500.00',
    currency: 'LKR',
    capacity: 10,
    sold: 0,
    remaining: 10,
    salesStartsAt: null,
    salesEndsAt: null,
    version: '7',
    ...overrides,
  }
}

export function registrationFixture(overrides: Partial<Registration> = {}): Registration {
  return {
    id: 'r1',
    event: {
      id: 'e1',
      title: 'Harbour Jazz Night',
      slug: 'harbour-jazz-night',
      startsAt: '2027-03-01T13:30:00Z',
      endsAt: '2027-03-01T17:30:00Z',
      timeZone: 'Asia/Colombo',
    },
    ticketTypeId: 't1',
    ticketTypeName: 'General',
    status: 'Registered',
    registeredAt: '2026-12-12T00:00:00Z',
    cancelledAt: null,
    ticketId: 'k1',
    ticketStatus: 'Valid',
    ...overrides,
  }
}
