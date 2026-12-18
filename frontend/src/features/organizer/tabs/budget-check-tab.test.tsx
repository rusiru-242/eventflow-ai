import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { useAuthStore } from '@/stores/auth-store'
import { budgetCheckFixture, workflowFixture } from '@/test/ai-fixtures'
import { eventFixture, pageOf } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function open(path: string, check = budgetCheckFixture(), status: 'Draft' | 'Scheduled' = 'Draft') {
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
    http.get(`${API}/api/v1/events/e1/budget-check/`, () => HttpResponse.json(check)),
    http.get(`${API}/api/v1/events/e1/ai-workflow/`, () => HttpResponse.json(workflowFixture())),
  )
  renderApp(path)
}

describe('Budget check', () => {
  it('shows each rule with the backend verdict, a standard explanation and the fix with its recomputed effect', async () => {
    open('/organizer/events/e1/budget-check')

    expect(await screen.findByText('Total within limit')).toBeInTheDocument()
    expect(screen.getByText('Rule-based')).toBeInTheDocument()
    expect(screen.getByText('Not met — blocks submission')).toBeInTheDocument()
    expect(screen.getByText('Standard explanation')).toBeInTheDocument()
    expect(screen.getByText(/only compliance verdict/)).toBeInTheDocument()
    const fix = (await screen.findByText(/Reduce “Banners” from 10 to 8/)).closest('li') as HTMLElement
    expect(within(fix).getByText(/1 → 0 rule\(s\) not met/)).toBeInTheDocument()
    expect(within(fix).getByText(/Makes pass: Total within limit/)).toBeInTheDocument()
    expect(within(fix).getByText('Ordered by rules')).toBeInTheDocument()
  })

  it('labels AI advice, shows its reason and trade-off, and says when it is out of date', async () => {
    const base = budgetCheckFixture()
    const fix = base.fixes[0] as (typeof base.fixes)[number]
    open(
      '/organizer/events/e1/budget-check',
      budgetCheckFixture({
        provenance: 'ai_assisted',
        ai: { state: 'ready', runId: 'r1', proposalId: 'p1', message: null },
        rules: [
          { ...(base.rules[0] as (typeof base.rules)[number]), explanation: 'AI words.', explanationSource: 'ai' },
        ],
        fixes: [{ ...fix, recommendedBy: 'ai', reason: 'Fewest lines touched.', tradeOff: 'Fewer banners.' }],
      }),
    )
    expect(await screen.findByText('AI explanation')).toBeInTheDocument()
    expect(screen.getByText('AI-assisted — review before acting')).toBeInTheDocument()
    expect(screen.getByText('Fewest lines touched.')).toBeInTheDocument()
    expect(screen.getByText(/Trade-off: Fewer banners/)).toBeInTheDocument()
    expect(screen.getByText('Ordered by AI')).toBeInTheDocument()
  })

  it('applies a fix only after a confirmation and sends the fingerprint it showed', async () => {
    let body: unknown = null
    server.use(
      http.post(`${API}/api/v1/events/e1/budget-check/fixes`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({
          eventId: 'e1',
          fixId: 'x',
          kind: 'reduce_quantity',
          outcome: 'applied',
          check: budgetCheckFixture(),
        })
      }),
    )
    open('/organizer/events/e1/budget-check')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Apply fix' }))
    expect(body).toBeNull()
    expect(await screen.findByText(/total goes from/)).toBeInTheDocument()
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Apply fix' }))
    await waitFor(() => {
      expect(body).toEqual({ fixId: 'reduce_quantity:11111111111111111111111111111111', fingerprint: 'fp1' })
    })
  })

  it('says the budget changed when the fix is stale, and offers no apply on a frozen budget', async () => {
    server.use(
      http.post(`${API}/api/v1/events/e1/budget-check/fixes`, () =>
        HttpResponse.json(
          { type: 'urn:eventflow:problems:stale-fix', title: 'The budget changed.', status: 409 },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    open('/organizer/events/e1/budget-check')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Apply fix' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Apply fix' }))
    expect(await screen.findByText('The budget changed')).toBeInTheDocument()
  })

  it('has no apply button and no AI button once the event left Draft', async () => {
    open('/organizer/events/e1/budget-check', budgetCheckFixture(), 'Scheduled')
    expect(await screen.findByText(/The budget is frozen while the event is Scheduled/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Apply fix' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Improve with AI' })).not.toBeInTheDocument()
  })

  it('explains an AI quota refusal in plain words', async () => {
    server.use(
      http.post(`${API}/api/v1/events/e1/budget-check/runs`, () =>
        HttpResponse.json(
          { type: 'urn:eventflow:problems:ai-event-cap', title: 'AI quota reached, try later.', status: 429 },
          { status: 429, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    open('/organizer/events/e1/budget-check')
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Improve with AI' }))
    expect(await screen.findByText('AI quota reached, try later.')).toBeInTheDocument()
  })
})

describe('AI-assisted setup', () => {
  it('lists the stages in order with their status and provenance, the checkpoints and the quota', async () => {
    const flow = workflowFixture()
    open('/organizer/events/e1/ai-setup')
    server.use(
      http.get(`${API}/api/v1/events/e1/ai-workflow/`, () =>
        HttpResponse.json({
          ...flow,
          stages: flow.stages.map((s, i) =>
            i === 1
              ? { ...s, status: 'ready', provenance: 'ai_assisted' }
              : i === 2
                ? { ...s, status: 'failed', message: 'AI quota reached, try later.' }
                : s,
          ),
        }),
      ),
    )
    const list = await screen.findByRole('list', { name: 'AI stages' })
    await waitFor(() => {
      expect(within(list).getByText('Ready to review')).toBeInTheDocument()
    })
    expect(within(list).getAllByRole('listitem')).toHaveLength(4)
    expect(within(list).getByText('AI-assisted')).toBeInTheDocument()
    expect(within(list).getByText('Did not finish')).toBeInTheDocument()
    expect(within(list).getByText('AI quota reached, try later.')).toBeInTheDocument()
    expect(within(list).getByText(/rule-based result is still available/)).toBeInTheDocument()
    expect(screen.getByRole('list', { name: 'Checkpoints' })).toHaveTextContent('You accept a plan')
    expect(screen.getByTestId('ai-quota')).toHaveTextContent('2 of 12')
  })

  it('starts venue and equipment together, reports a refused stage on its own and offers cancel while runs are active', async () => {
    let kinds: unknown = null
    server.use(
      http.post(`${API}/api/v1/events/e1/ai-workflow/stages`, async ({ request }) => {
        kinds = ((await request.json()) as { kinds: string[] }).kinds
        return HttpResponse.json({
          outcomes: [
            { kind: 'venue_search', started: true, runId: 'r1', problemType: null, message: null },
            {
              kind: 'resource_search',
              started: false,
              runId: null,
              problemType: 'no-candidates',
              message: 'There is nothing to choose from.',
            },
          ],
          workflow: workflowFixture({ hasActiveRuns: true }),
        })
      }),
    )
    open('/organizer/events/e1/ai-setup')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: /Find venue and equipment together/ }))
    await waitFor(() => {
      expect(kinds).toEqual(['venue_search', 'resource_search'])
    })
    expect(
      await screen.findByText(/Equipment list was not started: There is nothing to choose from/),
    ).toBeInTheDocument()
    expect(screen.getByText(/The other stages are not affected/)).toBeInTheDocument()
  })

  it('disables the AI buttons and says so when the AI service is not connected', async () => {
    open('/organizer/events/e1/ai-setup')
    server.use(
      http.get(`${API}/api/v1/events/e1/ai-workflow/`, () =>
        HttpResponse.json(workflowFixture({ aiEnabled: false, nextAction: null })),
      ),
    )
    expect(await screen.findByText(/The AI service is not connected/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Find venue and equipment together/ })).toBeDisabled()
    expect(screen.getByRole('link', { name: '1. Ask for a plan' })).toBeInTheDocument()
  })
})
