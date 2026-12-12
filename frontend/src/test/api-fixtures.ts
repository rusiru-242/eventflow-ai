import type {
  Allocation,
  Equipment,
  EventResponse,
  Registration,
  Reservation,
  TicketType,
  Venue,
} from '@/lib/api/types'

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

export function venueFixture(overrides: Partial<Venue> = {}): Venue {
  return {
    id: 'v1',
    name: 'Harbour Hall',
    slug: 'harbour-hall',
    description: null,
    addressLine1: '1 Marine Drive',
    addressLine2: null,
    city: 'Colombo',
    region: null,
    postalCode: null,
    country: 'LK',
    capacity: 300,
    hourlyRate: '5000.00',
    dailyRate: '30000.00',
    currency: 'LKR',
    timeZone: 'Asia/Colombo',
    isActive: true,
    managerId: 'm1',
    canManage: true,
    features: [{ id: 'f1', code: 'projector', name: 'Projector', notes: null }],
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '12',
    ...overrides,
  }
}

export function reservationFixture(overrides: Partial<Reservation> = {}): Reservation {
  return {
    id: 'res1',
    eventId: 'e1',
    venueId: 'v1',
    venueName: 'Harbour Hall',
    from: '2027-03-01T12:00:00Z',
    to: '2027-03-01T18:00:00Z',
    status: 'Held',
    holdExpiresAt: '2026-12-15T00:00:00Z',
    price: '30000.00',
    currency: 'LKR',
    confirmedAt: null,
    confirmedBy: null,
    createdAt: '2026-12-12T00:00:00Z',
    updatedAt: '2026-12-12T00:00:00Z',
    ...overrides,
  }
}

export function equipmentFixture(overrides: Partial<Equipment> = {}): Equipment {
  return {
    id: 'q1',
    categoryId: 'c1',
    categoryName: 'Audio',
    name: 'Wireless microphone',
    sku: 'WIRELE-0A1B2C',
    description: null,
    unitOfMeasure: 'unit',
    totalQuantity: 10,
    capacity: 10,
    dailyRate: '1500.00',
    currency: 'LKR',
    isSerialized: false,
    isActive: true,
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    version: '21',
    ...overrides,
  }
}

export function allocationFixture(overrides: Partial<Allocation> = {}): Allocation {
  return {
    id: 'al1',
    eventId: 'e1',
    equipmentId: 'q1',
    equipmentName: 'Wireless microphone',
    sku: 'WIRELE-0A1B2C',
    quantity: 4,
    from: '2027-03-01T12:00:00Z',
    to: '2027-03-01T18:00:00Z',
    status: 'Held',
    holdExpiresAt: '2026-12-15T00:00:00Z',
    confirmedAt: null,
    confirmedBy: null,
    cost: { amount: '6000.00', currency: 'LKR', dailyRate: '1500.00', days: 1, quantity: 4 },
    createdAt: '2026-12-12T00:00:00Z',
    updatedAt: '2026-12-12T00:00:00Z',
    ...overrides,
  }
}
