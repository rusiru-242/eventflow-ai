import { screen, waitFor, within } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { aiRunDetailFixture } from '@/test/ai-fixtures'
import { pageOf } from '@/test/api-fixtures'
import { useAuthStore } from '@/stores/auth-store'
import { meAs, type RoleName } from '@/test/roles'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'

function signInAs(role: RoleName) {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(meAs(role))
}

async function sidebarLabels(portalLabel: string) {
  const nav = await screen.findByRole('navigation', { name: `${portalLabel} navigation` })
  return within(nav)
    .getAllByRole('link')
    .map((link) => link.textContent.trim())
}

describe('route guards', () => {
  it('sends a signed-out visitor to sign in, keeping the page they asked for', async () => {
    useAuthStore.getState().clearSession(null)
    const { router } = renderApp('/admin/users')

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/login')
    })
    expect(router.state.location.search).toBe('?returnTo=%2Fadmin%2Fusers')
  })

  it('shows the 403 page when the user lacks the portal permission', async () => {
    signInAs('Attendee')
    const { router } = renderApp('/admin')

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/admin')
  })

  it('shows the 403 page for an admin page outside the staff member permissions', async () => {
    signInAs('VenueManager')
    renderApp('/admin/users')

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument()
  })

  it('opens an allowed admin page with only the permitted navigation', async () => {
    signInAs('VenueManager')
    server.use(http.get(`${API}/api/v1/venues`, () => HttpResponse.json(pageOf([]))))
    renderApp('/admin/venues')

    expect(await screen.findByRole('heading', { level: 1, name: 'Venues' })).toBeInTheDocument()
    expect(await sidebarLabels('Admin')).toEqual(['Overview', 'Venues'])
  })

  it('shows the run monitor on the AI workflows page', async () => {
    signInAs('SystemAdministrator')
    server.use(http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([aiRunDetailFixture().run]))))
    renderApp('/admin/ai-workflows')

    expect(await screen.findByRole('link', { name: 'Harbour Jazz Night' })).toHaveAttribute(
      'href',
      '/admin/ai-workflows/run-1',
    )
  })

  it('shows an organizer their organizer navigation', async () => {
    signInAs('EventOrganizer')
    renderApp('/organizer/events')

    expect(await sidebarLabels('Organizer')).toEqual([
      'Dashboard',
      'My events',
      'New event',
      'Notifications',
      'Profile',
    ])
    expect(screen.queryByRole('heading', { name: "You don't have access to this page" })).not.toBeInTheDocument()
  })

  it.each([
    ['Attendee', '/app'],
    ['EventOrganizer', '/organizer'],
    ['EventApprover', '/admin/approvals'],
    ['VenueManager', '/admin/venues'],
    ['ResourceManager', '/admin/resources'],
    ['SystemAdministrator', '/admin'],
  ] as const)('sends %s from /portal to %s', async (role, expected) => {
    signInAs(role)
    const { router } = renderApp('/portal')

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(expected)
    })
  })

  it('shows the styled 404 page for unknown URLs', async () => {
    renderApp('/no/such/page')
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument()
  })
})
