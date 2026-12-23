import { expect, test } from '@playwright/test'
import { call, expectStatus, iso, rows, type ApiResult } from './qa-api.ts'
import { account, loadCredentials, writesAllowed } from './qa-config.ts'

/**
 * Role-by-role business flows through the public API on the deployed host. They CREATE DATA (events, a venue, equipment, an approval policy,
 * registrations), all named "QA <run id>", and need QA_ALLOW_WRITES=1. The cleanup spec removes what it can; audit rows stay by design.
 */
test.describe.configure({ mode: 'serial', retries: 0 })
test.skip(!writesAllowed(), 'QA_ALLOW_WRITES=1 is not set: the mutating flows are skipped (read-only smoke only).')

const { runId } = (() => {
  try {
    return loadCredentials()
  } catch {
    return { runId: 'norun' }
  }
})()
const tag = `QA ${runId}`

function need<T>(value: T | undefined): T {
  if (value === undefined) throw new Error('An earlier flow step did not run: see its failure.')
  return value
}

interface Ref {
  id: string
}
interface PagedItems<T> {
  items: T[]
}

const state: {
  categoryId: string
  equipmentCategoryId: string
  equipmentCategoryName: string
  venueId: string
  equipmentId: string
  policyId: string
  standard?: Prepared
  highValue?: Prepared
} = { categoryId: '', equipmentCategoryId: '', equipmentCategoryName: '', venueId: '', equipmentId: '', policyId: '' }

interface Prepared {
  eventId: string
  slug: string
  ticketTypeId: string
  reservationId: string
  allocationIds: string[]
  requestId: string
}

function window(daysAhead: number): { startsAt: string; endsAt: string; from: string; to: string } {
  const start = new Date()
  start.setUTCDate(start.getUTCDate() + daysAhead)
  start.setUTCHours(10, 0, 0, 0)
  const end = new Date(start.getTime() + 2 * 3600_000)
  return {
    startsAt: iso(start),
    endsAt: iso(end),
    from: iso(new Date(start.getTime() - 30 * 60_000)),
    to: iso(new Date(end.getTime() + 30 * 60_000)),
  }
}

async function prepareEvent(
  label: string,
  daysAhead: number,
  searchVenues: boolean,
  items: { category: string; quantity: number; unitCost: string }[],
  totalLimit: string,
): Promise<Prepared> {
  const w = window(daysAhead)
  const created = await call<{ id: string; slug: string }>('POST', '/api/v1/events', {
    slot: 'organizer',
    body: {
      title: `${tag} ${label}`,
      description: 'Created by the EventFlow QA suite. Safe to delete.',
      categoryId: state.categoryId,
      timeZone: 'UTC',
      expectedAttendance: 50,
      visibility: 'Public',
      startsAt: w.startsAt,
      endsAt: w.endsAt,
    },
  })
  expectStatus(created, 201, 'create event')
  const eventId = created.body.id

  const ticket = await call<Ref>('POST', `/api/v1/events/${eventId}/ticket-types`, {
    slot: 'organizer',
    body: { name: 'General', price: '10.00', capacity: 40 },
  })
  expectStatus(ticket, 201, 'add ticket type')

  if (searchVenues) {
    // Venue search (rule-based filters; no AI provider is needed) runs while the event still holds no venue.
    expectStatus(
      await call('POST', `/api/v1/events/${eventId}/venue-shortlist/runs`, {
        slot: 'organizer',
        body: { attendees: 50, setupMinutes: 30, teardownMinutes: 30 },
      }),
      [200, 202],
      'venue search',
    )
  }

  const hold = await call<Ref>('POST', `/api/v1/events/${eventId}/reservations`, {
    slot: 'organizer',
    body: { venueId: state.venueId, from: w.from, to: w.to },
  })
  expectStatus(hold, 201, 'hold the venue')

  const allocation = await call<{ allocations: Ref[] }>('POST', `/api/v1/events/${eventId}/allocations`, {
    slot: 'organizer',
    body: { items: [{ equipmentId: state.equipmentId, quantity: 2 }], from: w.from, to: w.to },
  })
  expectStatus(allocation, 201, 'allocate equipment')

  expectStatus(
    await call('POST', `/api/v1/events/${eventId}/budget`, { slot: 'organizer', body: { totalLimit } }),
    201,
    'create budget',
  )
  const suggestions = await call<{ items: { key: string }[] }>('GET', `/api/v1/events/${eventId}/budget/suggestions`, {
    slot: 'organizer',
  })
  expectStatus(suggestions, 200, 'budget suggestions')
  expectStatus(
    await call('POST', `/api/v1/events/${eventId}/budget/suggestions/accept`, {
      slot: 'organizer',
      body: { keys: suggestions.body.items.map((s) => s.key) },
    }),
    200,
    'accept suggestions',
  )
  for (const item of items) {
    expectStatus(
      await call('POST', `/api/v1/events/${eventId}/budget/items`, {
        slot: 'organizer',
        body: { ...item, description: `${tag} ${item.category}` },
      }),
      201,
      'add budget item',
    )
  }

  return {
    eventId,
    slug: created.body.slug,
    ticketTypeId: ticket.body.id,
    reservationId: hold.body.id,
    allocationIds: allocation.body.allocations.map((a) => a.id),
    requestId: '',
  }
}

async function submit(prepared: Prepared): Promise<{ policyId: string }> {
  const submitted = await call<{ request: { id: string; policyId: string; status: string } }>(
    'POST',
    `/api/v1/events/${prepared.eventId}/submit-for-approval`,
    { slot: 'organizer', body: {} },
  )
  expectStatus(submitted, 200, 'submit for approval')
  prepared.requestId = submitted.body.request.id
  expect(submitted.body.request.status).toBe('Pending')
  return { policyId: submitted.body.request.policyId }
}

test.describe('setup by administrator, venue manager and resource manager', () => {
  test('reference data and the QA venue, equipment and high-value policy', async () => {
    const categories = await call<PagedItems<Ref> | Ref[]>('GET', '/api/v1/event-categories', { slot: 'organizer' })
    expectStatus(categories, 200, 'event categories')
    const list = Array.isArray(categories.body) ? categories.body : categories.body.items
    expect(list.length, 'the reference seed has event categories').toBeGreaterThan(0)
    state.categoryId = list[0]?.id ?? ''

    const equipmentCategories = await call<PagedItems<Ref> | Ref[]>('GET', '/api/v1/equipment-categories', {
      slot: 'resource',
    })
    expectStatus(equipmentCategories, 200, 'equipment categories')
    const eqList: (Ref & { name?: string })[] = Array.isArray(equipmentCategories.body)
      ? equipmentCategories.body
      : equipmentCategories.body.items
    state.equipmentCategoryId = eqList[0]?.id ?? ''
    state.equipmentCategoryName = eqList[0]?.name ?? ''

    const venue = await call<Ref>('POST', '/api/v1/venues', {
      slot: 'admin',
      body: {
        name: `${tag} Hall`,
        addressLine1: '1 QA Street',
        city: 'Colombo',
        country: 'LK',
        capacity: 500,
        hourlyRate: '100.00',
        timeZone: 'UTC',
      },
    })
    expectStatus(venue, 201, 'create venue')
    state.venueId = venue.body.id
    expectStatus(
      await call('PUT', `/api/v1/venues/${state.venueId}/manager`, {
        slot: 'admin',
        body: { managerId: account('venue').id },
      }),
      200,
      'assign venue manager',
    )
    const asManager = await call<{ canManage: boolean }>('GET', `/api/v1/venues/${state.venueId}`, { slot: 'venue' })
    expect(asManager.body.canManage).toBe(true)

    const equipment = await call<Ref>('POST', '/api/v1/equipment', {
      slot: 'resource',
      body: {
        categoryId: state.equipmentCategoryId,
        name: `${tag} Projector`,
        dailyRate: '50.00',
        isSerialized: false,
        initialQuantity: 20,
      },
    })
    expectStatus(equipment, 201, 'create equipment')
    state.equipmentId = equipment.body.id

    // Re-running with the same run id must not stack identical policies (which one wins would then be arbitrary).
    const existing = await call<PagedItems<Ref & { name: string; isActive: boolean }>>(
      'GET',
      '/api/v1/approval-policies?pageSize=100',
      { slot: 'admin' },
    )
    const reuse = rows<Ref & { name: string; isActive: boolean }>(existing.body).find(
      (p) => p.name === `${tag} high-value` && p.isActive,
    )
    const policy = reuse
      ? undefined
      : await call<Ref>('POST', '/api/v1/approval-policies', {
          slot: 'admin',
          body: {
            name: `${tag} high-value`,
            appliesTo: 'ManualEvent',
            condition: { all: [{ field: 'budget.total', op: 'gt', value: 1_000_000 }] },
            requiredRole: 'EventApprover',
            minApprovals: 2,
            sortOrder: 5,
            isActive: true,
          },
        })
    if (policy) expectStatus(policy, 201, 'create the high-value policy')
    state.policyId = reuse ? reuse.id : (policy?.body.id ?? '')
  })
})

test.describe('organizer to published event, one approval', () => {
  test('organizer: event, tickets, venue search (rule-based), holds, equipment, budget check, submit', async () => {
    const prepared = await prepareEvent('Standard', 40, true, [], '50000.00')
    state.standard = prepared

    const resource = await call('POST', `/api/v1/events/${prepared.eventId}/resource-proposal/runs`, {
      slot: 'organizer',
      body: {
        attendees: 50,
        setupMinutes: 30,
        teardownMinutes: 30,
        needs: [{ category: state.equipmentCategoryName, quantity: 2 }],
      },
    })
    expectStatus(resource, [200, 202], 'equipment list run')

    const check = await call('POST', `/api/v1/events/${prepared.eventId}/budget-check/runs`, { slot: 'organizer' })
    expectStatus(check, [200, 202, 409], 'budget check run')
    expectStatus(
      await call('GET', `/api/v1/events/${prepared.eventId}/budget/evaluation`, { slot: 'organizer' }),
      200,
      'budget evaluation',
    )

    const { policyId } = await submit(prepared)
    expect(policyId).not.toBe(state.policyId) // below the high-value threshold: the standard policy applies
  })

  test('approver decides; the organizer cannot decide their own request', async () => {
    const prepared = need(state.standard)
    const own = await call('POST', `/api/v1/approvals/${prepared.requestId}/decisions`, {
      slot: 'organizer',
      body: { decision: 'Approve' },
    })
    expect([403, 404, 409]).toContain(own.status)

    const inbox = await call<PagedItems<Ref>>('GET', '/api/v1/approvals?status=Pending&pageSize=100', {
      slot: 'approver1',
    })
    expectStatus(inbox, 200, 'approver inbox')
    expect(inbox.body.items.map((i) => i.id)).toContain(prepared.requestId)
    const decided = await call<{ request: { status: string } }>(
      'POST',
      `/api/v1/approvals/${prepared.requestId}/decisions`,
      { slot: 'approver1', body: { decision: 'Approve', comment: 'QA approval' } },
    )
    expectStatus(decided, 200, 'approve')
    expect(decided.body.request.status).toBe('Approved')
  })

  test('venue manager and resource manager confirm the holds; organizer schedules and publishes', async () => {
    const prepared = need(state.standard)
    expectStatus(
      await call('POST', `/api/v1/reservations/${prepared.reservationId}/confirm`, { slot: 'venue' }),
      200,
      'venue manager confirms',
    )
    for (const id of prepared.allocationIds)
      expectStatus(
        await call('POST', `/api/v1/allocations/${id}/confirm`, { slot: 'resource' }),
        200,
        'resource manager confirms',
      )
    const scheduled = await call<{ status: string }>('POST', `/api/v1/events/${prepared.eventId}/schedule`, {
      slot: 'organizer',
      body: {},
    })
    expectStatus(scheduled, 200, 'schedule')
    expect(scheduled.body.status).toBe('Scheduled')
    expectStatus(
      await call('POST', `/api/v1/events/${prepared.eventId}/transitions`, {
        slot: 'organizer',
        body: { to: 'Published' },
      }),
      200,
      'publish',
    )
    const page = await call<{ title: string }>('GET', `/api/v1/events/public/${prepared.slug}`, { anonymous: true })
    expectStatus(page, 200, 'public event page')
    expect(page.body.title).toContain(tag)
  })
})

test.describe('attendee', () => {
  test('browses, registers, gets a ticket with a QR code, is notified, cancels', async () => {
    const prepared = need(state.standard)
    const listed = await call<PagedItems<{ id: string }>>('GET', '/api/v1/events/public?pageSize=100', {
      slot: 'attendee',
    })
    expect(listed.body.items.map((e) => e.id)).toContain(prepared.eventId)

    const registered = await call<{ id: string; ticketId: string; status: string }>(
      'POST',
      `/api/v1/events/${prepared.eventId}/registrations`,
      { slot: 'attendee', body: { ticketTypeId: prepared.ticketTypeId } },
    )
    expectStatus(registered, 201, 'register')
    expect(registered.body.ticketId).toBeTruthy()

    const qr = await call('GET', `/api/v1/tickets/${registered.body.ticketId}/qr`, { slot: 'attendee' })
    expectStatus(qr, 200, 'ticket QR')
    expect(qr.text.length).toBeGreaterThan(20)
    const mine = await call<PagedItems<{ id: string }>>('GET', '/api/v1/me/tickets', { slot: 'attendee' })
    expect(mine.body.items.map((t) => t.id)).toContain(registered.body.ticketId)

    expectStatus(
      await call('DELETE', `/api/v1/registrations/${registered.body.id}`, { slot: 'attendee' }),
      [200, 204],
      'cancel the registration',
    )

    // Cancelling notifies the attendee through the outbox dispatcher (registering alone does not): poll for it.
    await expect
      .poll(
        async () =>
          (await call<PagedItems<unknown>>('GET', '/api/v1/notifications?pageSize=20', { slot: 'attendee' })).body.items
            .length,
        { timeout: 60_000, intervals: [2000] },
      )
      .toBeGreaterThan(0)
    const unread = await call<{ count?: number; unread?: number }>('GET', '/api/v1/notifications/unread-count', {
      slot: 'attendee',
    })
    expectStatus(unread, 200, 'unread count')
  })
})

test.describe('high-value event: two approvals', () => {
  test('a budget above 1,000,000 needs two different approvers', async () => {
    const prepared = await prepareEvent(
      'High value',
      55,
      false,
      [{ category: 'Catering', quantity: 1000, unitCost: '2000.00' }],
      '3000000.00',
    )
    state.highValue = prepared
    const { policyId } = await submit(prepared)
    expect(policyId).toBe(state.policyId)

    const first = await call<{ request: { status: string; approvals: number } }>(
      'POST',
      `/api/v1/approvals/${prepared.requestId}/decisions`,
      { slot: 'approver1', body: { decision: 'Approve' } },
    )
    expectStatus(first, 200, 'first approval')
    expect(first.body.request.status).toBe('Pending')
    expect(first.body.request.approvals).toBe(1)
    const again = await call('POST', `/api/v1/approvals/${prepared.requestId}/decisions`, {
      slot: 'approver1',
      body: { decision: 'Approve' },
    })
    expect([400, 409, 422]).toContain(again.status) // the same approver cannot count twice
    expectStatus(
      await call('POST', `/api/v1/events/${prepared.eventId}/schedule`, { slot: 'organizer', body: {} }),
      409,
      'scheduling before the quorum',
    )

    const second = await call<{ request: { status: string } }>(
      'POST',
      `/api/v1/approvals/${prepared.requestId}/decisions`,
      { slot: 'approver2', body: { decision: 'Approve' } },
    )
    expectStatus(second, 200, 'second approval')
    expect(second.body.request.status).toBe('Approved')
  })
})

test.describe('administrator', () => {
  test('users, audit logs, settings, overview, system health with e-mail status, AI runs', async () => {
    const users = await call<PagedItems<{ email: string }>>('GET', '/api/v1/users?pageSize=100', { slot: 'admin' })
    expectStatus(users, 200, 'users')
    expect(users.body.items.some((u) => u.email.includes(`.${runId.toLowerCase()}@`))).toBe(true)

    const audit = await call<PagedItems<{ action: string }>>('GET', '/api/v1/audit-logs?pageSize=20', { slot: 'admin' })
    expectStatus(audit, 200, 'audit logs')
    expect(audit.body.items.length).toBeGreaterThan(0)

    expectStatus(await call('GET', '/api/v1/settings', { slot: 'admin' }), 200, 'settings')
    expectStatus(await call('GET', '/api/v1/admin/overview', { slot: 'admin' }), 200, 'overview')
    const health = await call<{ databaseHealthy: boolean; email: { status: string } }>(
      'GET',
      '/api/v1/admin/system-health',
      { slot: 'admin' },
    )
    expectStatus(health, 200, 'system health')
    expect(health.body.databaseHealthy).toBe(true)
    expect(['Configured', 'Disabled', 'configured', 'disabled', 'DISABLED']).toContain(health.body.email.status)
    expectStatus(await call('GET', '/api/v1/ai/runs?pageSize=20', { slot: 'admin' }), 200, 'AI usage (runs)')

    // Permission boundaries: an attendee and an organizer cannot reach the admin endpoints.
    for (const slot of ['attendee', 'organizer'] as const) {
      const r: ApiResult = await call('GET', '/api/v1/users', { slot })
      expect(r.status, `${slot} must not list users`).toBe(403)
    }
  })
})
