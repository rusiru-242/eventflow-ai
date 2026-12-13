import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { hubAccessToken, reconnectPolicy } from '@/features/notifications/live'
import { safeNotificationLink } from '@/features/notifications/api'
import { useAuthStore } from '@/stores/auth-store'
import { notificationFixture, pageOf } from '@/test/api-fixtures'
import { tokenBody } from '@/test/auth-fixtures'
import { fakeHub } from '@/test/fake-signalr'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

function signIn(unread = 0) {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(
    meAs('Attendee'),
    http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread })),
    http.get(`${API}/api/v1/me/dashboard`, () =>
      HttpResponse.json({
        upcomingRegistrations: 0,
        nextRegistrations: [],
        validTickets: 0,
        waitlistEntries: 0,
        unreadNotifications: unread,
        recentNotifications: [],
      }),
    ),
  )
}

async function connected() {
  await waitFor(() => {
    expect(fakeHub.connections.at(-1)?.state).toBe('Connected')
  })
  return fakeHub.latest()
}

describe('live notifications', () => {
  it('connects to the hub with the access token and updates the bell live', async () => {
    signIn(2)
    renderApp('/app')

    expect(await screen.findByRole('button', { name: 'Notifications, 2 unread' })).toBeInTheDocument()
    const hub = await connected()
    expect(hub.url).toBe('http://localhost:5000/hubs/notifications')
    expect(hub.token).toBe('access-test')
    expect(hub.options.transport).toBe(1 | 2) // WebSockets or Server-Sent Events, never long polling

    act(() => {
      hub.emit('unreadCountChanged', { unread: 5 })
    })
    expect(await screen.findByRole('button', { name: 'Notifications, 5 unread' })).toBeInTheDocument()
    expect(screen.getByTestId('unread-badge')).toHaveTextContent('5')

    act(() => {
      hub.emit('notificationCreated', notificationFixture({ title: 'Event cancelled: Jazz' }))
    })
    expect(await screen.findByText('Event cancelled: Jazz')).toBeInTheDocument() // the toast
  })

  it('disconnects on sign-out', async () => {
    signIn()
    renderApp('/app')
    const hub = await connected()
    act(() => {
      useAuthStore.getState().clearSession('signed-out')
    })
    await waitFor(() => {
      expect(hub.state).toBe('Disconnected')
    })
  })

  it('refreshes a token that is about to expire before connecting', async () => {
    useAuthStore.getState().setSession('old-token', new Date(Date.now() + 5_000).toISOString())
    server.use(http.post(`${API}/api/v1/auth/refresh`, () => HttpResponse.json(tokenBody('fresh-token'))))
    expect(await hubAccessToken()).toBe('fresh-token')
  })

  it('backs off between reconnects and never gives up', () => {
    const delay = (n: number) =>
      reconnectPolicy.nextRetryDelayInMilliseconds({
        previousRetryCount: n,
        elapsedMilliseconds: 0,
        retryReason: new Error(),
      })
    expect(delay(0)).toBe(0)
    expect(delay(1)).toBeGreaterThanOrEqual(2_000)
    expect(delay(1)).toBeLessThanOrEqual(2_400)
    expect(delay(50)).toBeGreaterThanOrEqual(30_000)
    expect(delay(50)).toBeLessThanOrEqual(36_000)
  })

  it('follows only app-relative links', () => {
    expect(safeNotificationLink('/app/tickets')).toBe('/app/tickets')
    expect(safeNotificationLink('//evil.example')).toBeNull()
    expect(safeNotificationLink('/\\evil.example')).toBeNull()
    expect(safeNotificationLink('https://evil.example')).toBeNull()
    expect(safeNotificationLink(null)).toBeNull()
  })
})

describe('bell and notifications page', () => {
  it('lists the latest notifications in the bell and marks all read', async () => {
    signIn(1)
    let markedAll = false
    server.use(
      http.get(`${API}/api/v1/notifications`, () => HttpResponse.json(pageOf([notificationFixture()], 1, 5))),
      http.post(`${API}/api/v1/notifications/read-all`, () => {
        markedAll = true
        return HttpResponse.json({ marked: 1, unread: 0 })
      }),
      http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: markedAll ? 0 : 1 })),
    )
    renderApp('/app')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Notifications, 1 unread' }))

    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('You have a seat: Harbour Jazz Night')).toBeInTheDocument()
    expect(within(dialog).getByRole('link', { name: 'View all notifications' })).toHaveAttribute(
      'href',
      '/app/notifications',
    )
    await user.click(within(dialog).getByRole('button', { name: 'Mark all read' }))
    await waitFor(() => {
      expect(markedAll).toBe(true)
    })
    expect(await screen.findByRole('button', { name: 'Notifications' })).toBeInTheDocument()
  })

  it('the page filters unread and marks one read', async () => {
    signIn(1)
    const queries: string[] = []
    let readId: string | null = null
    server.use(
      http.get(`${API}/api/v1/notifications`, ({ request }) => {
        queries.push(new URL(request.url).search)
        return HttpResponse.json(
          pageOf([
            notificationFixture(),
            notificationFixture({ id: 'n2', title: 'Old one', readAt: '2026-12-11T00:00:00Z' }),
          ]),
        )
      }),
      http.post(`${API}/api/v1/notifications/:id/read`, ({ params }) => {
        readId = String(params.id)
        return HttpResponse.json(notificationFixture({ readAt: '2026-12-12T09:00:00Z' }))
      }),
    )
    renderApp('/app/notifications')
    const user = userEvent.setup()

    const unreadItem = await screen.findByRole('article', { name: 'You have a seat: Harbour Jazz Night (unread)' })
    expect(screen.getByRole('article', { name: 'Old one' })).toBeInTheDocument()
    await user.click(within(unreadItem).getByRole('button', { name: 'Mark read' }))
    await waitFor(() => {
      expect(readId).toBe('n1')
    })
    expect(within(unreadItem).getByRole('link', { name: 'Open' })).toHaveAttribute('href', '/app/tickets')

    await user.click(screen.getByRole('tab', { name: /Unread/ }))
    await waitFor(() => {
      expect(queries.at(-1)).toContain('unread=true')
    })
  })

  it('shows an empty state', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/notifications`, () => HttpResponse.json(pageOf([]))))
    renderApp('/app/notifications')
    expect(await screen.findByText('No notifications yet')).toBeInTheDocument()
  })
})
