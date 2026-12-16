import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import type { OrganizerDashboard, Readiness } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'
import { eventFixture, pageOf, ticketTypeFixture } from '@/test/api-fixtures'
import { aiRunDetailFixture } from '@/test/ai-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function signIn() {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('EventOrganizer'),
    http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 0 })),
    http.get(`${API}/api/v1/event-categories`, () =>
      HttpResponse.json([{ id: 'c1', name: 'Concert', slug: 'concert', isActive: true }]),
    ),
  )
}

function readinessFixture(overrides: Partial<Readiness> = {}): Readiness {
  return {
    eventId: 'e1',
    status: 'Draft',
    actions: [
      { action: 'edit', allowed: true, reasons: [] },
      { action: 'submit', allowed: false, reasons: ['Reserve a venue for the event first.'] },
      { action: 'cancel', allowed: true, reasons: [] },
      { action: 'delete', allowed: true, reasons: [] },
    ],
    items: [
      {
        key: 'dates',
        label: 'Start and end time',
        ok: true,
        detail: 'Set.',
        startsAt: '2027-03-01T13:30:00Z',
        endsAt: '2027-03-01T17:30:00Z',
        link: '/organizer/events/e1',
        requiredFor: ['submit'],
        expiresAt: null,
      },
      {
        key: 'venue-reservation',
        label: 'Venue reservation',
        ok: false,
        detail: 'Reserve a venue for the event first.',
        link: '/organizer/events/e1/venues',
        requiredFor: ['submit'],
        expiresAt: null,
      },
    ],
    warnings: [],
    evaluatedAt: '2026-12-13T10:00:00Z',
    timeZone: 'Asia/Colombo',
    version: '41',
    ...overrides,
  }
}

function workspace(readiness: Readiness = readinessFixture(), event = eventFixture()) {
  server.use(
    http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([]))),
    http.get(`${API}/api/v1/events/e1`, () => HttpResponse.json(event)),
    http.get(`${API}/api/v1/events/e1/readiness`, () => HttpResponse.json(readiness)),
    http.get(`${API}/api/v1/events/e1/history`, () =>
      HttpResponse.json([{ toStatus: 'Draft', changedAt: '2026-12-01T00:00:00Z', fromStatus: null, reason: null }]),
    ),
  )
}

const dashboardFixture: OrganizerDashboard = {
  totalEvents: 3,
  eventsByStatus: [
    { status: 'Draft', count: 2 },
    { status: 'Published', count: 1 },
  ],
  upcoming: [
    {
      id: 'e2',
      title: 'Winter Gala',
      slug: 'winter-gala',
      status: 'Published',
      startsAt: '2027-01-10T13:00:00Z',
      endsAt: '2027-01-10T17:00:00Z',
      timeZone: 'Asia/Colombo',
      registered: 15,
      capacity: 20,
    },
  ],
  pendingActions: [
    {
      kind: 'hold-expiring',
      eventId: 'e1',
      eventTitle: 'Harbour Jazz Night',
      message: 'The venue hold expires soon.',
      dueAt: '2027-01-01T00:00:00Z',
      link: '/organizer/events/e1/venues',
    },
  ],
  registrations: { registered: 15, checkedIn: 0, byEvent: [] },
  generatedAt: '2026-12-13T10:00:00Z',
}

describe('organizer dashboard', () => {
  it('shows counts, pending actions with their links, upcoming events and the status chart as a table', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/organizer/dashboard`, () => HttpResponse.json(dashboardFixture)))
    renderApp('/organizer')

    expect(await screen.findByRole('heading', { level: 1, name: 'Organizer dashboard' })).toBeInTheDocument()
    expect(await screen.findByText('The venue hold expires soon.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open' })).toHaveAttribute('href', '/organizer/events/e1/venues')
    expect(screen.getByRole('link', { name: 'Winter Gala' })).toHaveAttribute('href', '/organizer/events/e2')
    expect(screen.getByText('No registrations yet')).toBeInTheDocument()

    // The Recharts chunk is imported on demand; under a loaded test run that can take more than a second.
    const table = await screen.findByRole('table', { name: 'Events by status' }, { timeout: 10_000 })
    expect(within(table).getByRole('cell', { name: 'Draft' })).toBeInTheDocument()
    expect(within(table).getByRole('cell', { name: '2' })).toBeInTheDocument()
  })

  it('invites a new organizer to create the first event', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/organizer/dashboard`, () =>
        HttpResponse.json({
          ...dashboardFixture,
          totalEvents: 0,
          eventsByStatus: [],
          upcoming: [],
          pendingActions: [],
        }),
      ),
    )
    renderApp('/organizer')
    expect(await screen.findByText('No events yet')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Create an event' })).toHaveAttribute('href', '/organizer/events/new')
  })
})

describe('my events', () => {
  it('lists events and asks the API for the chosen status and sort', async () => {
    signIn()
    const urls: string[] = []
    server.use(
      http.get(`${API}/api/v1/events/mine`, ({ request }) => {
        urls.push(request.url)
        return HttpResponse.json(
          pageOf([
            {
              id: 'e1',
              title: 'Harbour Jazz Night',
              slug: 'harbour-jazz-night',
              status: 'Draft',
              category: { id: 'c1', name: 'Concert', slug: 'concert' },
              startsAt: null,
              endsAt: null,
              timeZone: 'Asia/Colombo',
              visibility: 'Public',
              updatedAt: '2026-12-01T00:00:00Z',
            },
          ]),
        )
      }),
    )
    renderApp('/organizer/events')
    expect(await screen.findByRole('link', { name: 'Harbour Jazz Night' })).toHaveAttribute(
      'href',
      '/organizer/events/e1',
    )
    expect(urls.at(-1)).toContain('sort=updatedAt%3Adesc')

    await userEvent.selectOptions(screen.getByLabelText('Status'), 'Published')
    await waitFor(() => {
      expect(urls.at(-1)).toContain('status=Published')
    })
    await userEvent.click(screen.getByRole('button', { name: /Starts/ }))
    await waitFor(() => {
      expect(urls.at(-1)).toMatch(/sort=startsAt%3A(asc|desc)/)
    })
  })
})

describe('new event wizard', () => {
  it('validates each step, converts local times to UTC and opens the created draft', async () => {
    signIn()
    let body: Record<string, unknown> | undefined
    server.use(
      http.post(`${API}/api/v1/events`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>
        return HttpResponse.json(eventFixture({ title: 'Product launch' }), { status: 201 })
      }),
    )
    workspace(readinessFixture(), eventFixture({ title: 'Product launch' }))
    const { router } = renderApp('/organizer/events/new')

    expect(await screen.findByRole('heading', { name: 'Step 1 of 4: Basics' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /Next/ }))
    expect(await screen.findByText('Enter a title.')).toBeInTheDocument()
    expect(screen.getByText('Choose a category.')).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText('Title'), 'Product launch')
    await userEvent.selectOptions(screen.getByLabelText('Category'), 'c1')
    await userEvent.click(screen.getByRole('button', { name: /Next/ }))

    expect(await screen.findByRole('heading', { name: 'Step 2 of 4: Date and time' })).toHaveFocus()
    await userEvent.selectOptions(screen.getByLabelText('Time zone'), 'Asia/Colombo')
    await userEvent.type(screen.getByLabelText('Starts'), '2027-03-01T19:00')
    await userEvent.type(screen.getByLabelText('Ends'), '2027-03-01T18:00')
    await userEvent.click(screen.getByRole('button', { name: /Next/ }))
    expect(await screen.findByText('The end must be after the start.')).toBeInTheDocument()
    await userEvent.clear(screen.getByLabelText('Ends'))
    await userEvent.type(screen.getByLabelText('Ends'), '2027-03-01T23:00')
    await userEvent.click(screen.getByRole('button', { name: /Next/ }))

    expect(await screen.findByRole('heading', { name: 'Step 3 of 4: Audience' })).toBeInTheDocument()
    await userEvent.clear(screen.getByLabelText('Expected attendance'))
    await userEvent.type(screen.getByLabelText('Expected attendance'), '250')
    await userEvent.click(screen.getByLabelText(/Private/))
    await userEvent.click(screen.getByRole('button', { name: /Next/ }))

    expect(await screen.findByRole('heading', { name: 'Step 4 of 4: Review' })).toBeInTheDocument()
    expect(screen.getByText('Product launch')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Create event' }))

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/organizer/events/e1')
    })
    expect(body).toMatchObject({
      title: 'Product launch',
      categoryId: 'c1',
      timeZone: 'Asia/Colombo',
      startsAt: '2027-03-01T13:30:00Z',
      endsAt: '2027-03-01T17:30:00Z',
      expectedAttendance: 250,
      visibility: 'Private',
      description: null,
    })
    expect(await screen.findByRole('heading', { level: 1, name: 'Product launch' })).toBeInTheDocument()
  })
})

describe('event workspace', () => {
  it('shows the readiness checklist and enables only the actions the API allows, with reasons', async () => {
    signIn()
    workspace()
    renderApp('/organizer/events/e1')

    expect(await screen.findByRole('heading', { level: 1, name: 'Harbour Jazz Night' })).toBeInTheDocument()
    expect(screen.getByText('1 of 2 done')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Fix: Venue reservation' })).toHaveAttribute(
      'href',
      '/organizer/events/e1/venues',
    )
    const submit = screen.getByRole('button', { name: 'Submit for approval' })
    expect(submit).toBeDisabled()
    expect(submit).toHaveAccessibleDescription('Reserve a venue for the event first.')
    expect(screen.getByRole('button', { name: 'Delete draft' })).toBeEnabled()
    expect(screen.queryByRole('button', { name: 'Publish' })).not.toBeInTheDocument()

    const nav = screen.getByRole('navigation', { name: 'Event sections' })
    expect(within(nav).getByRole('link', { name: 'Overview' })).toHaveAttribute('aria-current', 'page')
    expect(within(nav).getByRole('link', { name: 'AI planning' })).toHaveAttribute(
      'href',
      '/organizer/events/e1/planning',
    )
  })

  it('submits for approval after confirming and refreshes readiness', async () => {
    signIn()
    let readinessCalls = 0
    let submitted = false
    server.use(
      http.get(`${API}/api/v1/events/e1`, () => HttpResponse.json(eventFixture())),
      http.get(`${API}/api/v1/events/e1/history`, () => HttpResponse.json([])),
      http.get(`${API}/api/v1/events/e1/readiness`, () => {
        readinessCalls += 1
        return HttpResponse.json(
          readinessFixture({ actions: [{ action: 'submit', allowed: !submitted, reasons: [] }] }),
        )
      }),
      http.post(`${API}/api/v1/events/e1/submit-for-approval`, () => {
        submitted = true
        return HttpResponse.json({ request: {}, warnings: [], holdsExtended: [] })
      }),
    )
    renderApp('/organizer/events/e1')
    await userEvent.click(await screen.findByRole('button', { name: 'Submit for approval' }))
    const dialog = await screen.findByRole('alertdialog')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Submit for approval' }))

    expect(await screen.findByText('Submitted for approval.')).toBeInTheDocument()
    await waitFor(() => {
      expect(readinessCalls).toBeGreaterThan(1)
    })
    expect(submitted).toBe(true)
  })

  it('says the event was changed elsewhere when a save gets 412, and reloads on request', async () => {
    signIn()
    let version = '41'
    server.use(
      http.get(`${API}/api/v1/events/e1`, () => HttpResponse.json(eventFixture({ version }))),
      http.get(`${API}/api/v1/events/e1/readiness`, () => HttpResponse.json(readinessFixture())),
      http.get(`${API}/api/v1/events/e1/history`, () => HttpResponse.json([])),
      http.put(`${API}/api/v1/events/e1`, ({ request }) => {
        expect(request.headers.get('If-Match')).toBe('"41"')
        version = '42'
        return HttpResponse.json(
          { type: 'urn:eventflow:problems:precondition-failed', title: 'The record has changed.', status: 412 },
          { status: 412, headers: { 'Content-Type': 'application/problem+json' } },
        )
      }),
    )
    renderApp('/organizer/events/e1')
    const title = await screen.findByLabelText('Title')
    await userEvent.clear(title)
    await userEvent.type(title, 'Harbour Jazz Night II')
    await userEvent.click(screen.getByRole('button', { name: 'Save details' }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('This event was changed elsewhere — reload')
    await userEvent.click(within(alert).getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(screen.queryByText(/This event was changed elsewhere/)).not.toBeInTheDocument()
    })
    expect(screen.getByLabelText('Title')).toHaveValue('Harbour Jazz Night')
  })

  it('selects the saved category even when the categories arrive after the form, and shows local times', async () => {
    signIn()
    workspace()
    server.use(
      http.get(`${API}/api/v1/event-categories`, async () => {
        await delay(50)
        return HttpResponse.json([{ id: 'c1', name: 'Concert', slug: 'concert', isActive: true }])
      }),
    )
    renderApp('/organizer/events/e1')
    await screen.findByRole('option', { name: 'Concert' }, { timeout: 10_000 })
    expect(screen.getByLabelText('Category')).toHaveValue('c1')
    expect(screen.queryByText(/13:30 UTC|T13:30/)).not.toBeInTheDocument()
  })

  it('lists ticket types and adds one', async () => {
    signIn()
    workspace()
    let posted: unknown
    server.use(
      http.get(`${API}/api/v1/events/e1/ticket-types`, () => HttpResponse.json([ticketTypeFixture()])),
      http.post(`${API}/api/v1/events/e1/ticket-types`, async ({ request }) => {
        posted = await request.json()
        return HttpResponse.json(ticketTypeFixture({ id: 't2', name: 'VIP' }), { status: 201 })
      }),
    )
    renderApp('/organizer/events/e1/tickets')
    expect(await screen.findByRole('cell', { name: 'General' })).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Name'), 'VIP')
    await userEvent.clear(screen.getByLabelText('Price'))
    await userEvent.type(screen.getByLabelText('Price'), '5000')
    await userEvent.click(screen.getByRole('button', { name: 'Add ticket type' }))
    expect(await screen.findByText('Ticket type added.')).toBeInTheDocument()
    expect(posted).toMatchObject({ name: 'VIP', price: '5000', capacity: 100, currency: null })
  })

  it('shows a rate-limited attendee export as a wait message', async () => {
    signIn()
    workspace()
    server.use(
      http.get(`${API}/api/v1/events/e1/attendees`, () => HttpResponse.json(pageOf([]))),
      http.get(`${API}/api/v1/events/e1/attendees/export`, () =>
        HttpResponse.json(
          { type: 'about:blank', title: 'Too Many Requests', status: 429 },
          { status: 429, headers: { 'Retry-After': '42', 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    renderApp('/organizer/events/e1/attendees')
    await userEvent.click(await screen.findByRole('button', { name: 'Export CSV' }))
    expect(await screen.findByText('Too many exports.')).toBeInTheDocument()
    expect(screen.getByText('Try again in 42 seconds.')).toBeInTheDocument()
  })
})

describe('AI planning', () => {
  it('says what saving does before there is a run, and saves a real planning request', async () => {
    signIn()
    workspace()
    let body: unknown
    const saved: unknown[] = []
    server.use(
      http.get(`${API}/api/v1/events/e1/planning-requests`, () => HttpResponse.json(saved)),
      http.post(`${API}/api/v1/events/e1/planning-requests`, async ({ request }) => {
        body = await request.json()
        const eventRequest = {
          id: 'r1',
          eventId: 'e1',
          version: 1,
          objectives: 'Launch the product to 200 partners.',
          requirements: {
            expectedAttendance: 200,
            format: 'InPerson',
            requiredVenueFeatures: ['projector'],
            equipmentWishes: [{ categoryOrItem: 'Microphone', quantity: 2 }],
          },
          submittedBy: 'u1',
          submittedAt: '2026-12-13T10:00:00Z',
        }
        saved.unshift(eventRequest)
        return HttpResponse.json({ eventRequest, aiStatus: 'not-enabled', workflowId: null }, { status: 201 })
      }),
    )
    renderApp('/organizer/events/e1/planning')

    expect(await screen.findByText('AI planning is a preview')).toBeInTheDocument()
    await userEvent.type(await screen.findByLabelText('Objectives'), 'Launch the product to 200 partners.')
    await userEvent.clear(screen.getByLabelText('Expected attendance'))
    await userEvent.type(screen.getByLabelText('Expected attendance'), '200')
    await userEvent.type(screen.getByLabelText('Required venue features'), 'projector')
    await userEvent.click(screen.getByRole('button', { name: 'Add item' }))
    await userEvent.type(screen.getByLabelText('Item 1'), 'Microphone')
    await userEvent.clear(screen.getByLabelText('Quantity of item 1'))
    await userEvent.type(screen.getByLabelText('Quantity of item 1'), '2')
    await userEvent.click(screen.getByRole('button', { name: 'Save planning request' }))

    expect(await screen.findByText('Planning request saved (version 1).')).toBeInTheDocument()
    expect(await screen.findByText('Version 1')).toBeInTheDocument()
    expect(body).toMatchObject({
      objectives: 'Launch the product to 200 partners.',
      requirements: {
        expectedAttendance: 200,
        format: 'InPerson',
        preferredWindow: { from: '2027-03-01T13:30:00Z', to: '2027-03-01T17:30:00Z' },
        requiredVenueFeatures: ['projector'],
        equipmentWishes: [{ categoryOrItem: 'Microphone', quantity: 2 }],
        budgetLimit: null,
      },
    })
  })

  it('shows an empty proposal page without any made-up proposal', async () => {
    signIn()
    workspace()
    renderApp('/organizer/events/e1/proposal')
    expect(await screen.findByText('No AI proposal for this event')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Plan it manually' })).toHaveAttribute(
      'href',
      '/organizer/events/e1/venues',
    )
    expect(
      within(screen.getByRole('navigation', { name: 'Event sections' })).getByRole('link', { name: 'AI planning' }),
    ).toBeInTheDocument()
  })

  function withRun(detail = aiRunDetailFixture()) {
    server.use(
      http.get(`${API}/api/v1/events/e1/planning-requests`, () => HttpResponse.json([])),
      http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([detail.run]))),
      http.get(`${API}/api/v1/ai/runs/run-1`, () => HttpResponse.json(detail)),
    )
  }

  it('shows the latest run, labelled as demo output, with a link to its proposal', async () => {
    signIn()
    workspace()
    withRun()
    renderApp('/organizer/events/e1/planning')

    expect(await screen.findByText('Demo output: the built-in Fake model')).toBeInTheDocument()
    expect(screen.getByRole('progressbar', { name: 'Run progress' })).toHaveAttribute('value', '100')
    expect(screen.getByRole('link', { name: 'Read the proposal' })).toHaveAttribute(
      'href',
      '/organizer/events/e1/proposal',
    )
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument()
  })

  it('retries a failed run', async () => {
    signIn()
    workspace()
    withRun(
      aiRunDetailFixture('e1', {
        status: 'Failed',
        progressPercent: 0,
        error: 'The AI service could not be reached.',
        proposalId: null,
      }),
    )
    let retried = false
    server.use(
      http.post(`${API}/api/v1/ai/runs/run-1/retry`, () => {
        retried = true
        return HttpResponse.json(aiRunDetailFixture('e1', { status: 'Queued', proposalId: null }).run)
      }),
    )
    renderApp('/organizer/events/e1/planning')

    expect(await screen.findByText('The AI service could not be reached.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('Run queued again.')).toBeInTheDocument()
    expect(retried).toBe(true)
  })

  it('shows the plan sections, the checks and the review label', async () => {
    signIn()
    workspace()
    withRun()
    renderApp('/organizer/events/e1/proposal')

    expect(await screen.findByText('Demo summary for 200 guests.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Proposal, version 1' })).toBeInTheDocument()
    for (const name of [
      'Event outline',
      'Tasks',
      'Venue criteria',
      'Equipment needs',
      'Budget outline',
      'Assumptions',
    ]) {
      expect(screen.getByRole('heading', { name })).toBeInTheDocument()
    }
    expect(screen.getByText('The agenda fits inside the event')).toBeInTheDocument()
    expect(screen.getAllByText('AI-generated suggestion — review before accepting').length).toBeGreaterThan(0)
    expect(screen.getByRole('button', { name: 'Accept suggestion' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /execute/i })).not.toBeInTheDocument()
  })

  it('accepts after confirming', async () => {
    signIn()
    workspace()
    withRun()
    let accepted = false
    server.use(
      http.post(`${API}/api/v1/proposals/p1/accept`, () => {
        accepted = true
        return HttpResponse.json({
          proposal: aiRunDetailFixture().proposals[0],
          applied: ['budgetOutline'],
          proposalOnly: [],
        })
      }),
    )
    renderApp('/organizer/events/e1/proposal')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Accept suggestion' }))
    expect(accepted).toBe(false)
    await user.click(await screen.findByRole('button', { name: 'Accept' }))

    await waitFor(() => {
      expect(accepted).toBe(true)
    })
  })

  it('rejects only with a reason', async () => {
    signIn()
    workspace()
    withRun()
    let body: unknown = null
    server.use(
      http.post(`${API}/api/v1/proposals/p1/reject`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({ proposal: aiRunDetailFixture().proposals[0], applied: [], proposalOnly: [] })
      }),
    )
    renderApp('/organizer/events/e1/proposal')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Reject' }))
    const confirm = await screen.findByRole('button', { name: 'Reject suggestion' })
    expect(confirm).toBeDisabled()
    await user.type(screen.getByLabelText('Reason'), 'Too expensive.')
    await user.click(confirm)

    await waitFor(() => {
      expect(body).toEqual({ reason: 'Too expensive.' })
    })
  })

  it('explains a proposal that failed the checks and offers no accept', async () => {
    signIn()
    workspace()
    const detail = aiRunDetailFixture()
    const proposal = detail.proposals[0]
    if (!proposal) throw new Error('fixture')
    proposal.status = 'Invalid'
    proposal.validation = [{ ruleCode: 'CURRENCY', severity: 'Blocking', passed: false, message: 'Wrong currency.' }]
    withRun(detail)
    renderApp('/organizer/events/e1/proposal')

    expect(await screen.findByText('Wrong currency.')).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent('failed the checks')
    expect(screen.queryByRole('button', { name: 'Accept suggestion' })).not.toBeInTheDocument()
  })

  it('does not call the built-in model a real one', async () => {
    signIn()
    workspace()
    withRun(aiRunDetailFixture('e1', { model: 'fake-demo-model' }))
    renderApp('/organizer/events/e1/proposal')

    expect(await screen.findByText('Demo output: the built-in Fake model')).toBeInTheDocument()
  })

  it('says demo data only when a real model wrote the proposal', async () => {
    signIn()
    workspace()
    const detail = aiRunDetailFixture('e1', { model: 'some-model' })
    withRun(detail)
    renderApp('/organizer/events/e1/proposal')

    expect(await screen.findByText('Demo data only: non-production AI tier')).toBeInTheDocument()
  })
})
