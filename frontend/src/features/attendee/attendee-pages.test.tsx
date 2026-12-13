import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { useAuthStore } from '@/stores/auth-store'
import {
  notificationFixture,
  pageOf,
  preferencesFixture,
  publicEventSummaryFixture,
  registrationFixture,
} from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function signIn() {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('Attendee'),
    http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 1 })),
  )
}

const future = new Date(Date.now() + 10 * 86_400_000).toISOString()
const futureEnd = new Date(Date.now() + 10 * 86_400_000 + 3 * 3_600_000).toISOString()
const upcoming = registrationFixture({
  event: { ...registrationFixture().event, startsAt: future, endsAt: futureEnd },
})

describe('attendee dashboard', () => {
  it('shows the counts, the next events and the latest notifications', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/me/dashboard`, () =>
        HttpResponse.json({
          upcomingRegistrations: 2,
          nextRegistrations: [upcoming],
          validTickets: 2,
          waitlistEntries: 1,
          unreadNotifications: 1,
          recentNotifications: [notificationFixture()],
        }),
      ),
    )
    renderApp('/app')

    const stat = (label: string) => {
      const card = screen.getByText(label).closest('div')?.parentElement
      if (!card) throw new Error(`No stat card for ${label}`)
      return card
    }
    expect(await screen.findByText('Upcoming registrations')).toBeInTheDocument()
    expect(stat('Upcoming registrations')).toHaveTextContent('2')
    expect(stat('On a waitlist')).toHaveTextContent('1')
    expect(screen.getByRole('link', { name: 'Harbour Jazz Night' })).toHaveAttribute(
      'href',
      '/events/harbour-jazz-night',
    )
    expect(screen.getByRole('link', { name: 'Show ticket' })).toHaveAttribute('href', '/app/tickets/k1')
    expect(screen.getByText('You have a seat: Harbour Jazz Night')).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: /Welcome, / })).toBeInTheDocument()
  })

  it('shows empty states and an error state', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/me/dashboard`, () =>
        HttpResponse.json({
          upcomingRegistrations: 0,
          nextRegistrations: [],
          validTickets: 0,
          waitlistEntries: 0,
          unreadNotifications: 0,
          recentNotifications: [],
        }),
      ),
    )
    renderApp('/app')
    expect(await screen.findByText('No upcoming events')).toBeInTheDocument()
    expect(screen.getByText('No notifications yet')).toBeInTheDocument()
  })

  it('offers a retry when the dashboard fails', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/me/dashboard`, () => HttpResponse.error()))
    renderApp('/app')
    expect(await screen.findByRole('button', { name: /retry/i })).toBeInTheDocument()
  })
})

describe('my registrations', () => {
  it('cancels a registration after confirming', async () => {
    signIn()
    let deleted: string | null = null
    server.use(
      http.get(`${API}/api/v1/me/registrations`, () => HttpResponse.json(pageOf([upcoming]))),
      http.delete(`${API}/api/v1/registrations/:id`, ({ params }) => {
        deleted = String(params.id)
        return new HttpResponse(null, { status: 204 })
      }),
    )
    renderApp('/app/registrations')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Cancel registration' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).getByText(/stops working/)).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Cancel registration' }))
    await waitFor(() => {
      expect(deleted).toBe('r1')
    })
    expect(await screen.findByText('Registration cancelled.')).toBeInTheDocument()
  })

  it('does not offer to cancel an event that has started, and leaves a waitlist', async () => {
    signIn()
    let left: string | null = null
    server.use(
      http.get(`${API}/api/v1/me/registrations`, () =>
        HttpResponse.json(
          pageOf([
            registrationFixture({
              event: {
                ...registrationFixture().event,
                startsAt: '2020-01-01T00:00:00Z',
                endsAt: '2099-01-01T00:00:00Z',
              },
            }),
          ]),
        ),
      ),
      http.get(`${API}/api/v1/me/waitlist`, () =>
        HttpResponse.json(
          pageOf([
            {
              id: 'w1',
              event: upcoming.event,
              ticketTypeId: 't1',
              ticketTypeName: 'VIP',
              position: 3,
              joinedAt: '2026-12-12T00:00:00Z',
              promotedAt: null,
            },
          ]),
        ),
      ),
      http.delete(`${API}/api/v1/waitlist/:id`, ({ params }) => {
        left = String(params.id)
        return new HttpResponse(null, { status: 204 })
      }),
    )
    renderApp('/app/registrations')
    const user = userEvent.setup()

    expect(await screen.findByRole('link', { name: 'Show ticket' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel registration' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('tab', { name: 'Waitlist' }))
    expect(await screen.findByText(/VIP · place 3/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Leave waitlist' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Leave waitlist' }))
    await waitFor(() => {
      expect(left).toBe('w1')
    })
  })

  it('shows an empty state', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/me/registrations`, () => HttpResponse.json(pageOf([]))))
    renderApp('/app/registrations')
    expect(await screen.findByText('No registrations yet')).toBeInTheDocument()
  })
})

describe('discover', () => {
  it('lists the public events inside the portal', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/event-categories`, () => HttpResponse.json([])),
      http.get(`${API}/api/v1/events/public`, () => HttpResponse.json(pageOf([publicEventSummaryFixture()], 1, 12))),
    )
    renderApp('/app/discover')
    expect(await screen.findByRole('link', { name: 'Harbour Jazz Night' })).toHaveAttribute(
      'href',
      '/events/harbour-jazz-night',
    )
  })
})

describe('profile', () => {
  it('saves only the notification settings that changed', async () => {
    signIn()
    let sent: unknown = null
    server.use(
      http.get(`${API}/api/v1/me/notification-preferences`, () => HttpResponse.json(preferencesFixture())),
      http.put(`${API}/api/v1/me/notification-preferences`, async ({ request }) => {
        sent = await request.json()
        const next = preferencesFixture()
        next.items = next.items.map((item) =>
          item.channel === 'Email' && item.type === 'reservation.held'
            ? { ...item, enabled: true, isDefault: false }
            : item,
        )
        return HttpResponse.json(next)
      }),
    )
    renderApp('/app/profile')
    const user = userEvent.setup()

    const save = await screen.findByRole('button', { name: 'Save notification settings' })
    expect(save).toBeDisabled()
    const emailHeld = screen.getByRole('checkbox', { name: 'E-mail: Venue hold to confirm' })
    expect(emailHeld).not.toBeChecked()
    expect(screen.getByRole('checkbox', { name: 'E-mail: Approval requested' })).toBeChecked()
    await user.click(emailHeld)
    await user.click(save)

    await waitFor(() => {
      expect(sent).toEqual({ items: [{ channel: 'Email', type: 'reservation.held', enabled: true }] })
    })
    expect(await screen.findByText('Notification settings saved.')).toBeInTheDocument()
    expect(screen.getByRole('checkbox', { name: 'E-mail: Venue hold to confirm' })).toBeChecked()
  })

  it('updates the profile and signs out after a password change', async () => {
    signIn()
    let profile: unknown = null
    let password: unknown = null
    server.use(
      http.get(`${API}/api/v1/me/notification-preferences`, () => HttpResponse.json(preferencesFixture())),
      http.put(`${API}/api/v1/me/profile`, async ({ request }) => {
        profile = await request.json()
        return new HttpResponse(null, { status: 204 })
      }),
      http.post(`${API}/api/v1/me/change-password`, async ({ request }) => {
        password = await request.json()
        return new HttpResponse(null, { status: 204 })
      }),
    )
    renderApp('/app/profile')
    const user = userEvent.setup()

    const first = await screen.findByLabelText('First name')
    await user.clear(first)
    await user.type(first, 'Ada')
    await user.click(screen.getByRole('button', { name: 'Save details' }))
    await waitFor(() => {
      expect(profile).toMatchObject({ firstName: 'Ada' })
    })

    await user.type(screen.getByLabelText('Current password'), 'Old-Password-1')
    await user.type(screen.getByLabelText('New password'), 'Brand-New-Pass-2')
    await user.type(screen.getByLabelText('Repeat the new password'), 'Brand-New-Pass-3')
    await user.click(screen.getByRole('button', { name: 'Change password' }))
    expect(await screen.findByText('The passwords do not match.')).toBeInTheDocument()

    await user.clear(screen.getByLabelText('Repeat the new password'))
    await user.type(screen.getByLabelText('Repeat the new password'), 'Brand-New-Pass-2')
    await user.click(screen.getByRole('button', { name: 'Change password' }))
    await waitFor(() => {
      expect(password).toEqual({ currentPassword: 'Old-Password-1', newPassword: 'Brand-New-Pass-2' })
    })
    await waitFor(() => {
      expect(useAuthStore.getState().status).toBe('anonymous')
    })
  })
})
