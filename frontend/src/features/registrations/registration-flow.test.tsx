import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { outcomeFor } from '@/features/registrations/outcome'
import { ApiError } from '@/lib/api-client'
import { useAuthStore } from '@/stores/auth-store'
import { problem } from '@/test/auth-fixtures'
import { publicEventFixture, publicTicketTypeFixture, registrationFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

const EVENT_URL = `${API}/api/v1/events/public/harbour-jazz-night`
const REGISTER_URL = `${API}/api/v1/events/e1/registrations`
const WAITLIST_URL = `${API}/api/v1/events/e1/waitlist`

function signedInOn(event = publicEventFixture()) {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('Attendee'),
    http.get(EVENT_URL, () => HttpResponse.json(event)),
  )
  renderApp('/events/harbour-jazz-night')
  return userEvent.setup()
}

async function registerButton() {
  const tickets = await screen.findByRole('list', { name: 'Tickets' })
  return within(tickets).getByRole('button', { name: 'Register' })
}

describe('registration flow', () => {
  it('registers with an Idempotency-Key and links to the ticket', async () => {
    const keys: (string | null)[] = []
    let body: unknown = null
    server.use(
      http.post(REGISTER_URL, async ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'))
        body = await request.json()
        return HttpResponse.json(registrationFixture(), { status: 201 })
      }),
    )
    const user = signedInOn()
    await user.click(await registerButton())

    expect(await screen.findByText('You are registered (General).')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Go to my tickets' })).toHaveAttribute('href', '/app/tickets')
    expect(keys).toHaveLength(1)
    expect(keys[0]).toMatch(/^[0-9a-f-]{36}$/)
    expect(body).toEqual({ ticketTypeId: 't1' })
  })

  it('resends the same key on "Try again" after a network error, and a new attempt gets a new key', async () => {
    const keys: string[] = []
    let failNext = true
    server.use(
      http.post(REGISTER_URL, ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key') ?? '')
        if (failNext) {
          failNext = false
          return HttpResponse.error()
        }
        return problem(409, 'You are already registered for this event.', 'already-registered')
      }),
    )
    const user = signedInOn()
    await user.click(await registerButton())
    await user.click(await screen.findByRole('button', { name: 'Try again' }))

    expect(await screen.findByText('You are already registered for this event.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'See my registrations' })).toHaveAttribute('href', '/app/registrations')
    expect(keys).toHaveLength(2)
    expect(keys[1]).toBe(keys[0])

    await user.click(await registerButton())
    await screen.findByText('You are already registered for this event.')
    expect(keys).toHaveLength(3)
    expect(keys[2]).not.toBe(keys[0])
  })

  it('offers the waitlist when the last seat was just taken', async () => {
    server.use(
      http.post(REGISTER_URL, () => problem(409, 'This ticket type is sold out.', 'sold-out')),
      http.post(WAITLIST_URL, () =>
        HttpResponse.json(
          {
            id: 'w1',
            event: registrationFixture().event,
            ticketTypeId: 't1',
            ticketTypeName: 'General',
            position: 2,
            joinedAt: '2026-12-12T00:00:00Z',
            promotedAt: null,
          },
          { status: 201 },
        ),
      ),
    )
    const user = signedInOn()
    await user.click(await registerButton())
    const notice = await screen.findByText('The last seat was just taken. You can join the waitlist instead.')
    await user.click(within(notice.parentElement ?? document.body).getByRole('button', { name: 'Join the waitlist' }))

    expect(await screen.findByText('You are on the waitlist (General).')).toBeInTheDocument()
    expect(screen.getByText(/Your place: 2\./)).toBeInTheDocument()
  })

  it('a sold-out ticket type goes straight to the waitlist', async () => {
    let called = false
    server.use(
      http.post(WAITLIST_URL, () => {
        called = true
        return problem(409, 'You are already on the waitlist for this event.', 'already-waitlisted')
      }),
    )
    const user = signedInOn(
      publicEventFixture({ ticketTypes: [publicTicketTypeFixture({ remaining: 0, soldOut: true })] }),
    )
    const tickets = await screen.findByRole('list', { name: 'Tickets' })
    await user.click(within(tickets).getByRole('button', { name: 'Join the waitlist' }))

    expect(await screen.findByText('You are already on the waitlist for this event.')).toBeInTheDocument()
    expect(called).toBe(true)
  })

  it('explains closed sales', async () => {
    server.use(http.post(REGISTER_URL, () => problem(409, 'Sales for this ticket type are closed.', 'sales-closed')))
    const user = signedInOn()
    await user.click(await registerButton())
    expect(await screen.findByText('Sales for this ticket type are closed.')).toBeInTheDocument()
  })

  it('shows when sales open for a ticket type that is not on sale yet', async () => {
    signedInOn(
      publicEventFixture({
        ticketTypes: [publicTicketTypeFixture({ salesOpen: false, salesStartsAt: '2099-01-01T04:30:00Z' })],
      }),
    )
    const tickets = await screen.findByRole('list', { name: 'Tickets' })
    expect(within(tickets).getByRole('button', { name: /Sales open/ })).toBeDisabled()
  })

  it('maps every error to the right message', () => {
    const tt = publicTicketTypeFixture()
    const err = (status: number | undefined, slug?: string) =>
      new ApiError('x', status, slug ? { problemType: `urn:eventflow:problems:${slug}` } : {})
    expect(outcomeFor(err(409, 'own-event'), tt, 'register').kind).toBe('own-event')
    expect(outcomeFor(err(409, 'registration-closed'), tt, 'register').kind).toBe('registration-closed')
    expect(outcomeFor(err(503), tt, 'register').kind).toBe('retryable')
    expect(outcomeFor(err(undefined), tt, 'waitlist')).toMatchObject({ kind: 'retryable', action: 'waitlist' })
    expect(outcomeFor(err(400), tt, 'register').kind).toBe('failed')
  })
})
