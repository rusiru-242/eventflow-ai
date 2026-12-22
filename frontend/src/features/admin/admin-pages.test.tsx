import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { useAuthStore } from '@/stores/auth-store'
import { dayKey } from '@/features/admin/calendar-model'
import { pageOf, venueFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs, type RoleName } from '@/test/roles'

const unread = http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 0 }))

function signIn(role: RoleName, ...handlers: Parameters<typeof server.use>) {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(...handlers, meAs(role), unread)
}

const get = (path: string, body: unknown) => http.get(`${API}/api/v1${path}`, () => HttpResponse.json(body as object))

describe('staff screens: failed loads', () => {
  it.each([
    '/admin',
    '/admin/users',
    '/admin/users/u1',
    '/admin/roles',
    '/admin/events',
    '/admin/events/e1',
    '/admin/venues',
    '/admin/venues/reservations',
    '/admin/venues/v1',
    '/admin/resources',
    '/admin/resources/e1',
    '/admin/resources/allocations',
    '/admin/resources/shortages',
    '/admin/budgets',
    '/admin/approvals',
    '/admin/approvals/a1',
    '/admin/approvals/policies',
    '/admin/audit-logs',
    '/admin/settings',
    '/admin/contact-messages',
  ])('%s shows the API error with a retry', async (path) => {
    signIn(
      'SystemAdministrator',
      // Everything except the session fails; `me` and the unread count are answered first.
      meAs('SystemAdministrator'),
      unread,
      http.get(`${API}/api/v1/*`, () =>
        HttpResponse.json({ title: 'The server failed.', status: 500 }, { status: 500 }),
      ),
    )
    renderApp(path)

    expect((await screen.findAllByRole('button', { name: 'Retry' })).length).toBeGreaterThan(0)
    expect(screen.getAllByText('The server failed.').length).toBeGreaterThan(0)
  })
})

describe('staff screens: empty lists', () => {
  it.each([
    ['/admin/users', 'No users match'],
    ['/admin/events', 'No events match'],
    ['/admin/venues', 'No venues'],
    ['/admin/venues/reservations', 'No venues'],
    ['/admin/resources', 'No equipment'],
    ['/admin/resources/allocations', 'No allocations'],
    ['/admin/budgets', 'No budgets match'],
    ['/admin/approvals', 'Nothing to decide'],
    ['/admin/approvals/policies', 'No policies'],
    ['/admin/audit-logs', 'No entries match'],
    ['/admin/contact-messages', 'No messages'],
  ])('%s says so', async (path, text) => {
    const lists = ['/budget-rules', '/approval-policies', '/roles', '/equipment-categories', '/event-categories']
    signIn(
      'SystemAdministrator',
      ...lists.map((list) => get(list, [])),
      meAs('SystemAdministrator'),
      unread,
      http.get(`${API}/api/v1/*`, () => HttpResponse.json(pageOf([]))),
    )
    renderApp(path)

    expect(await screen.findByText(text)).toBeInTheDocument()
  })
})

const overview = {
  usersByRole: null,
  eventsByStatus: null,
  pendingApprovals: null,
  holdsExpiring: null,
  activeShortages: null,
  outbox: null,
  recentActivity: null,
  generatedAt: '2026-12-13T10:00:00Z',
}

describe('overview', () => {
  it('shows a venue manager only the figures the API gave, and no system health', async () => {
    signIn('VenueManager', get('/admin/overview', { ...overview, holdsExpiring: { venue: 3, equipment: null } }))
    renderApp('/admin')

    expect(await screen.findByText('Venue holds expiring soon')).toBeInTheDocument()
    expect(screen.queryByText('Equipment holds expiring soon')).not.toBeInTheDocument()
    expect(screen.queryByText('Pending approvals')).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'System health' })).not.toBeInTheDocument()
  })

  it('warns about dead letters and lists the background jobs', async () => {
    signIn(
      'SystemAdministrator',
      get('/admin/overview', { ...overview, outbox: { pending: 0, deadLetter: 2 } }),
      get('/admin/system-health', {
        version: '1.0.0',
        databaseHealthy: true,
        outbox: { pending: 0, deadLetter: 2 },
        email: { status: 'Disabled', sent: 0, failed: 0, dropped: 0 },
        jobs: [
          {
            name: 'HoldExpiry',
            enabled: true,
            intervalSeconds: 60,
            lastStartedAt: null,
            lastFinishedAt: null,
            lastOutcome: null,
            itemsProcessed: null,
          },
        ],
        note: 'Per instance.',
        checkedAt: '2026-12-13T10:00:00Z',
      }),
    )
    renderApp('/admin')

    expect(await screen.findByRole('alert')).toHaveTextContent('2 outbox message(s)')
    expect(await screen.findByText('HoldExpiry')).toBeInTheDocument()
    expect(screen.getByText('Not run yet')).toBeInTheDocument()
  })
})

describe('permission matrix', () => {
  it('keeps the administrator column read only and requires a reason to save', async () => {
    let sent: unknown
    signIn(
      'SystemAdministrator',
      get('/roles', [
        { id: 'r1', name: 'SystemAdministrator', description: '', isSystem: true, permissionCount: 1, userCount: 1 },
        { id: 'r2', name: 'VenueManager', description: '', isSystem: true, permissionCount: 0, userCount: 2 },
      ]),
      get('/permissions', [{ code: 'venues.read', module: 'Venues', description: 'View venues' }]),
      get('/roles/r1/permissions', { roleId: 'r1', roleName: 'SystemAdministrator', permissions: ['venues.read'] }),
      get('/roles/r2/permissions', { roleId: 'r2', roleName: 'VenueManager', permissions: [] }),
      http.put(`${API}/api/v1/roles/r2/permissions`, async ({ request }) => {
        sent = await request.json()
        return new HttpResponse(null, { status: 204 })
      }),
    )
    const user = userEvent.setup()
    renderApp('/admin/roles')

    expect(await screen.findByRole('checkbox', { name: 'System administrator: venues.read' })).toBeDisabled()
    await user.click(screen.getByRole('checkbox', { name: 'Venue manager: venues.read' }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: 'Save' }))
    expect(within(dialog).getByRole('alert')).toHaveTextContent('Say why')
    expect(sent).toBeUndefined()

    await user.type(within(dialog).getByLabelText('Reason'), 'Venue staff need it')
    await user.click(within(dialog).getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(sent).toEqual({ permissions: ['venues.read'], reason: 'Venue staff need it' })
    })
  })
})

const approval = {
  request: {
    id: 'a1',
    eventId: 'e1',
    eventTitle: 'Harbour Jazz Night',
    eventStatus: 'UnderReview',
    organizerId: 'u1',
    organizerName: 'Nimal',
    eventStartsAt: null,
    eventEndsAt: null,
    status: 'Pending',
    policyId: 'p1',
    policyName: 'High value',
    requiredRoleId: 'r1',
    requiredRole: 'EventApprover',
    minApprovals: 2,
    approvals: 1,
    requestedBy: 'u1',
    requestedAt: '2026-12-10T10:00:00Z',
    closedAt: null,
    budgetPlanned: null,
    currency: null,
  },
  decisions: [],
  event: {
    id: 'e1',
    title: 'Harbour Jazz Night',
    status: 'UnderReview',
    organizerId: 'u1',
    organizerName: 'Nimal',
    categoryName: 'Concert',
    categorySlug: 'concert',
    startsAt: null,
    endsAt: null,
    timeZone: 'Asia/Colombo',
    expectedAttendance: 100,
  },
  budget: null,
  reservation: null,
  allocations: [],
}

describe('approval detail', () => {
  it('shows the quorum and requires a comment to reject', async () => {
    let sent: unknown
    signIn(
      'EventApprover',
      get('/approvals/a1', approval),
      get('/events/e1/readiness', { eventId: 'e1', status: 'UnderReview', actions: [], items: [], warnings: [] }),
      http.post(`${API}/api/v1/approvals/a1/decisions`, async ({ request }) => {
        sent = await request.json()
        return HttpResponse.json({ request: approval.request, decision: {}, eventStatus: 'Rejected' })
      }),
    )
    const user = userEvent.setup()
    renderApp('/admin/approvals/a1')

    expect(await screen.findByText('1 of 2 approvals from Event approver')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Override' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }))
    expect(within(dialog).getByText('A comment is required.')).toBeInTheDocument()
    expect(sent).toBeUndefined()

    await user.type(within(dialog).getByLabelText('Comment'), 'Over capacity')
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }))
    await waitFor(() => {
      expect(sent).toEqual({ decision: 'Reject', comment: 'Over capacity', override: false })
    })
  })
  it('shows which AI took part and what people did with it, next to the backend verdict', async () => {
    signIn(
      'EventApprover',
      get('/approvals/a1', approval),
      get('/events/e1/readiness', { eventId: 'e1', status: 'UnderReview', actions: [], items: [], warnings: [] }),
      get('/approvals/a1/ai-assistance', {
        approvalId: 'a1',
        eventId: 'e1',
        used: true,
        runs: [
          {
            kind: 'budget_check',
            title: 'Budget check',
            status: 'AwaitingReview',
            runId: 'r1',
            createdAt: '2026-12-10T09:00:00Z',
            finishedAt: null,
            ai: true,
          },
          {
            kind: 'venue_search',
            title: 'Venue shortlist',
            status: 'Failed',
            runId: 'r2',
            createdAt: '2026-12-10T09:05:00Z',
            finishedAt: null,
            ai: false,
          },
        ],
        humanActions: [
          {
            action: 'ai.budget_fix_applied',
            description: 'The organizer applied a budget fix.',
            actorId: 'u1',
            at: '2026-12-10T09:30:00Z',
          },
        ],
        ruleExplanations: [{ ruleCode: 'TOTAL_WITHIN_LIMIT', text: 'The total is above the limit.' }],
        statement: 'AI only proposes. The rule results are the only compliance verdict.',
      }),
    )
    renderApp('/admin/approvals/a1')

    const runs = await screen.findByRole('list', { name: 'AI runs' })
    expect(within(runs).getByText('AI-assisted')).toBeInTheDocument()
    expect(within(runs).getByText('No AI result')).toBeInTheDocument()
    expect(screen.getByText(/The organizer applied a budget fix/)).toBeInTheDocument()
    expect(screen.getByText('The total is above the limit.')).toBeInTheDocument()
    expect(screen.getByText(/only compliance verdict/)).toBeInTheDocument()
  })

  it('says plainly when no AI was used', async () => {
    signIn(
      'EventApprover',
      get('/approvals/a1', approval),
      get('/events/e1/readiness', { eventId: 'e1', status: 'UnderReview', actions: [], items: [], warnings: [] }),
      get('/approvals/a1/ai-assistance', {
        approvalId: 'a1',
        eventId: 'e1',
        used: false,
        runs: [],
        humanActions: [],
        ruleExplanations: [],
        statement: 'AI only proposes.',
      }),
    )
    renderApp('/admin/approvals/a1')
    expect(await screen.findByText(/No AI was used for this event/)).toBeInTheDocument()
  })
})

describe('policy builder', () => {
  it('validates condition rows before saving and sends the API shape', async () => {
    let sent: { condition?: unknown } | undefined
    signIn(
      'SystemAdministrator',
      get('/approval-policies', []),
      http.post(`${API}/api/v1/approval-policies`, async ({ request }) => {
        sent = (await request.json()) as { condition?: unknown }
        return HttpResponse.json({ id: 'p1' }, { status: 201 })
      }),
    )
    const user = userEvent.setup()
    renderApp('/admin/approvals/policies')

    await user.click(await screen.findByRole('button', { name: 'New policy' }))
    const dialog = await screen.findByRole('dialog')
    await user.type(within(dialog).getByLabelText('Name'), 'Large events')
    await user.click(within(dialog).getByRole('button', { name: 'Add condition' }))
    await user.type(within(dialog).getByLabelText('Value 1'), 'lots')
    await user.click(within(dialog).getByRole('button', { name: 'Save policy' }))
    expect(within(dialog).getByText('Enter a number.')).toBeInTheDocument()
    expect(sent).toBeUndefined()

    await user.clear(within(dialog).getByLabelText('Value 1'))
    await user.type(within(dialog).getByLabelText('Value 1'), '500000')
    await user.click(within(dialog).getByRole('button', { name: 'Save policy' }))
    await waitFor(() => {
      expect(sent?.condition).toEqual({ all: [{ field: 'budget.total', op: 'gt', value: 500000 }] })
    })
  })
})

describe('reservation calendar', () => {
  it('shows held, confirmed and blocked time with a hold countdown', async () => {
    // Hours after today's noon in the venue's zone, so no entry crosses midnight.
    const noon = Date.parse(`${dayKey(Date.now(), 'Asia/Colombo')}T12:00:00+05:30`)
    const at = (hours: number) => new Date(noon + hours * 3_600_000).toISOString()
    const venue = venueFixture()
    const reservation = {
      venueId: venue.id,
      venueName: venue.name,
      organizerId: 'u1',
      organizerName: 'Nimal',
      price: '1000.00',
      currency: 'LKR',
      confirmedAt: null,
    }
    signIn(
      'VenueManager',
      get('/venues', pageOf([{ ...venue, featureCodes: [] }])),
      get(
        '/reservations',
        pageOf([
          {
            ...reservation,
            id: 'h1',
            eventId: 'e1',
            eventTitle: 'Held show',
            from: at(1),
            to: at(2),
            status: 'Held',
            holdExpiresAt: new Date(Date.now() + 30 * 3_600_000).toISOString(),
          },
          {
            ...reservation,
            id: 'c1',
            eventId: 'e2',
            eventTitle: 'Confirmed show',
            from: at(3),
            to: at(4),
            status: 'Confirmed',
            holdExpiresAt: null,
          },
        ]),
      ),
      get(`/venues/${venue.id}/availability`, {
        venueId: venue.id,
        from: at(-24),
        to: at(48),
        detailed: true,
        busy: [{ kind: 'Blocked', from: at(5), to: at(6), reason: 'Painting' }],
      }),
    )
    const user = userEvent.setup()
    renderApp('/admin/venues/reservations')

    await user.click(await screen.findByRole('button', { name: 'Month' }))
    const days = await screen.findByRole('list', { name: 'Calendar days' })
    expect(within(days).getByText('Held')).toBeInTheDocument()
    expect(within(days).getByText('Confirmed')).toBeInTheDocument()
    expect(within(days).getByText('Blocked')).toBeInTheDocument()
    expect(within(days).getByText('Painting')).toBeInTheDocument()
    expect(within(days).getByText(/^Expires in 1 d/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm Held show' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Confirm Confirmed show' })).not.toBeInTheDocument()
  })
})

describe('settings concurrency', () => {
  const setting = {
    key: 'platform.name',
    type: 'string',
    value: 'EventFlow',
    label: 'Platform name',
    description: 'Named in e-mails.',
    readOnly: false,
    min: 2,
    max: 60,
    updatedAt: null,
  }

  it('sends the ETag of the last read and offers a reload when the page is stale', async () => {
    let seen: string | null = null
    signIn(
      'SystemAdministrator',
      http.get(`${API}/api/v1/settings`, () => HttpResponse.json([setting], { headers: { ETag: '"777"' } })),
      http.put(`${API}/api/v1/settings`, ({ request }) => {
        seen = request.headers.get('If-Match')
        return HttpResponse.json(
          { title: 'Precondition failed', status: 412, type: 'urn:eventflow:problems:precondition-failed' },
          { status: 412 },
        )
      }),
    )
    const user = userEvent.setup()
    renderApp('/admin/settings')

    const field = await screen.findByLabelText('Platform name')
    await user.clear(field)
    await user.type(field, 'Concurrent Events')
    await user.click(screen.getByRole('button', { name: 'Save settings' }))

    expect(await screen.findByText(/changed by someone else/)).toBeInTheDocument()
    expect(seen).toBe('"777"')
    expect(screen.getByRole('button', { name: 'Reload the latest settings' })).toBeInTheDocument()
  })
})
