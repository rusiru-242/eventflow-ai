import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { useAuthStore } from '@/stores/auth-store'
import { resourceProposalFixture } from '@/test/ai-fixtures'
import { eventFixture, pageOf } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function open(list = resourceProposalFixture(), status: 'Draft' | 'Scheduled' = 'Draft') {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('EventOrganizer'),
    http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 0 })),
    http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([]))),
    http.get(`${API}/api/v1/events/e1`, () => HttpResponse.json(eventFixture({ status }))),
    http.get(`${API}/api/v1/events/e1/readiness`, () =>
      HttpResponse.json({
        eventId: 'e1',
        status,
        actions: [],
        items: [],
        warnings: [],
        evaluatedAt: '',
        timeZone: 'Asia/Colombo',
        version: '1',
      }),
    ),
    http.get(`${API}/api/v1/events/e1/resource-proposal/`, () => HttpResponse.json(list)),
  )
  renderApp('/organizer/events/e1/find-equipment')
}

async function cardOf(title: string): Promise<HTMLElement> {
  const card = (await screen.findByText(title)).closest('li')
  if (!card) throw new Error('No card')
  return card
}

describe('Find equipment', () => {
  beforeEach(() => {
    localStorage.clear()
  })

  it('shows the rule-based list with availability, backend totals and a provenance badge, and holds nothing by itself', async () => {
    let posted = 0
    server.use(
      http.post(`${API}/api/v1/events/e1/resource-proposal/allocations`, () => (posted++, HttpResponse.json({}))),
    )
    open()

    expect(await screen.findByText('Chairs')).toBeInTheDocument()
    expect(screen.getByText('Rule-based')).toBeInTheDocument()
    expect(screen.getByText(/Estimated total for the list/)).toHaveTextContent(/54,000/)
    expect(screen.getByText(/2 unit\(s\) short/)).toBeInTheDocument()
    expect(screen.getByText(/Only 1 free at the busiest moment: 2 short/)).toBeInTheDocument()
    expect(screen.getByText(/Also matched: Folding chair \(200 free\)/)).toBeInTheDocument()
    expect(screen.queryByText(/AI-assisted/)).not.toBeInTheDocument()
    expect(posted).toBe(0)
  })

  it('labels an AI list and shows reasons, caveats and the substitution note', async () => {
    const base = resourceProposalFixture()
    const line = base.lines[0] as (typeof base.lines)[number]
    open(
      resourceProposalFixture({
        provenance: 'ai_assisted',
        ai: { state: 'ready' },
        note: 'Both lines fit.',
        lines: [
          {
            ...line,
            items: [
              {
                ...(line.items[0] as (typeof line.items)[number]),
                reason: 'Plenty free.',
                caveats: ['Check the seating plan.'],
                substitutionNote: 'Folding chairs also work.',
              },
            ],
          },
        ],
      }),
    )
    expect(await screen.findByText('AI-assisted — review before acting')).toBeInTheDocument()
    expect(screen.getByText('Plenty free.')).toBeInTheDocument()
    expect(screen.getByText('Check the seating plan.')).toBeInTheDocument()
    expect(screen.getByText(/Folding chairs also work/)).toBeInTheDocument()
    expect(screen.getByText('Both lines fit.')).toBeInTheDocument()
  })

  it('requests an allocation only after the confirmation, with the edited quantity and an idempotency key', async () => {
    let body: unknown
    let key: string | null = null
    server.use(
      http.post(`${API}/api/v1/events/e1/resource-proposal/allocations`, async ({ request }) => {
        body = await request.json()
        key = request.headers.get('Idempotency-Key')
        return HttpResponse.json({
          eventId: 'e1',
          held: 1,
          notHeld: 0,
          lines: [
            {
              needKey: 'chair',
              outcome: 'held',
              holds: [
                {
                  allocationId: 'a1',
                  equipmentId: 'q1',
                  equipmentName: 'Banquet chair',
                  quantity: 100,
                  holdExpiresAt: '2027-02-01T10:00:00Z',
                  cost: '15000.00',
                },
              ],
              total: '15000.00',
            },
          ],
        })
      }),
    )
    open()
    const card = await cardOf('Chairs')
    const qty = within(card).getByLabelText('Quantity of Banquet chair for Chairs')
    await userEvent.clear(qty)
    await userEvent.type(qty, '100')
    expect(within(card).getByText(/cost above is for the suggested quantity/i)).toBeInTheDocument()
    await userEvent.click(within(card).getByRole('button', { name: 'Request allocation' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).getByText(/72 hours/)).toBeInTheDocument()
    expect(body).toBeUndefined()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Request allocation' }))

    await waitFor(() => {
      expect(body).toBeDefined()
    })
    expect(body).toEqual({
      lines: [{ needKey: 'chair', items: [{ equipmentId: 'q1', quantity: 100 }] }],
      setupMinutes: 0,
      teardownMinutes: 0,
    })
    expect(key).toBeTruthy()
    expect(await screen.findByText(/Held: 100 × Banquet chair/)).toBeInTheDocument()
    expect(screen.getByText(/resource manager still has to confirm/)).toBeInTheDocument()
  })

  it('reports each line of "Request all" on its own: one held, one short', async () => {
    server.use(
      http.post(`${API}/api/v1/events/e1/resource-proposal/allocations`, () =>
        HttpResponse.json({
          eventId: 'e1',
          held: 1,
          notHeld: 1,
          lines: [
            {
              needKey: 'chair',
              outcome: 'held',
              holds: [
                {
                  allocationId: 'a1',
                  equipmentId: 'q1',
                  equipmentName: 'Banquet chair',
                  quantity: 120,
                  cost: '18000.00',
                },
              ],
              total: '18000.00',
            },
            {
              needKey: 'projector',
              outcome: 'shortage',
              holds: [],
              problem: 'urn:eventflow:problems:insufficient-stock',
              message: 'Not enough stock for every item in this window.',
            },
          ],
        }),
      ),
    )
    open()
    await screen.findByText('Chairs')
    await userEvent.click(screen.getByRole('button', { name: 'Request all' }))
    const dialog = await screen.findByRole('alertdialog')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Request all' }))
    expect(await screen.findByText(/Held: 120 × Banquet chair/)).toBeInTheDocument()
    expect(await screen.findByText(/not enough is free any more/i)).toBeInTheDocument()
    expect(screen.getByText(/Nothing\s+was changed for this line/)).toBeInTheDocument()
  })

  it('does not accept a quantity that is not a whole number', async () => {
    open()
    const card = await cardOf('Chairs')
    const qty = within(card).getByLabelText('Quantity of Banquet chair for Chairs')
    await userEvent.clear(qty)
    await userEvent.type(qty, '2.5')
    expect(within(card).getByText('Enter a whole number of 1 or more.')).toBeInTheDocument()
    expect(within(card).getByRole('button', { name: 'Request allocation' })).toBeDisabled()
  })

  it('dismisses a line in this browser and can show it again', async () => {
    open()
    const card = await cardOf('Chairs')
    await userEvent.click(within(card).getByRole('button', { name: 'Dismiss' }))
    expect(screen.queryByText('Chairs')).not.toBeInTheDocument()
    expect(JSON.parse(localStorage.getItem('eventflow.dismissed-equipment.e1') ?? '[]')).toEqual(['chair'])
    await userEvent.click(screen.getByRole('button', { name: 'Show 1 dismissed' }))
    expect(await screen.findByText('Chairs')).toBeInTheDocument()
  })

  it('says honestly when there is nothing to list, or nothing matches a need', async () => {
    open(resourceProposalFixture({ lines: [], grandTotal: '0.00', totalShortage: 0 }))
    expect(await screen.findByText('No equipment needs yet')).toBeInTheDocument()
  })

  it('shows a need without a match as such, with no request button', async () => {
    const base = resourceProposalFixture()
    open(
      resourceProposalFixture({
        lines: [
          {
            ...(base.lines[0] as (typeof base.lines)[number]),
            needKey: 'fog-machine',
            label: 'Fog machine',
            items: [],
            alternatives: [],
            status: 'no_candidates',
            lineTotal: '0.00',
            note: 'Nothing in the equipment catalog matches this need.',
          },
        ],
        grandTotal: '0.00',
        totalShortage: 0,
      }),
    )
    const card = await cardOf('Fog machine')
    expect(within(card).getByText('No match')).toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Request allocation' })).not.toBeInTheDocument()
  })

  it.each([
    ['failed', 'AI quota reached, try later', /AI quota reached, try later/],
    ['rejected', 'An item is not in the candidate list.', /rejected by validation/],
    ['not_enabled', null, /AI service is not connected/],
  ])('keeps the rule-based list and explains an AI run that is %s', async (state, message, text) => {
    open(resourceProposalFixture({ ai: { state, message } }))
    expect(await screen.findByText('Chairs')).toBeInTheDocument()
    expect(screen.getByText(text)).toBeInTheDocument()
    expect(screen.getByText('Rule-based')).toBeInTheDocument()
  })

  it('warns that a stale list is out of date and offers no request', async () => {
    open(resourceProposalFixture({ stale: true }))
    expect(await screen.findByText(/out of date/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Request allocation' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Request all' })).not.toBeInTheDocument()
  })

  it('starts an AI run with the typed needs and explains a refusal', async () => {
    let sent: unknown
    server.use(
      http.post(`${API}/api/v1/events/e1/resource-proposal/runs`, async ({ request }) => {
        sent = await request.json()
        return HttpResponse.json(
          { type: 'urn:eventflow:problems:ai-not-enabled', title: 'AI is not enabled', status: 501 },
          { status: 501, headers: { 'Content-Type': 'application/problem+json' } },
        )
      }),
    )
    open()
    await screen.findByText('Chairs')
    await userEvent.type(screen.getByLabelText('Extra needs'), 'microphones: 4, projector')
    await userEvent.click(screen.getByRole('button', { name: 'Improve with AI' }))
    expect(await screen.findByText(/AI service is not connected/)).toBeInTheDocument()
    expect(sent).toMatchObject({
      needs: [
        { category: 'microphones', quantity: 4 },
        { category: 'projector', quantity: null },
      ],
    })
  })

  it('offers no request once the event is past planning', async () => {
    open(resourceProposalFixture(), 'Scheduled')
    expect(await screen.findByText('Chairs')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Request allocation' })).not.toBeInTheDocument()
  })
})
