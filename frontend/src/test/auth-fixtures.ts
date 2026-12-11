import { vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import type { MeResponse } from '@/features/auth/api'
import { API } from '@/test/msw-server'

export const demoUser: MeResponse = {
  id: '0b9f8c1e-5d33-4bfb-9b5e-6f2f6f2b9a10',
  email: 'organizer@example.test',
  firstName: 'Olivia',
  lastName: 'Organizer',
  timeZone: 'Asia/Colombo',
  roles: ['EventOrganizer'],
  permissions: ['events.create', 'events.read_own'],
}

export function tokenBody(accessToken: string) {
  return { accessToken, accessTokenExpiresAt: '2030-01-01T00:15:00Z', tokenType: 'Bearer' }
}

export function problem(status: number, title: string, slug = 'unauthorized') {
  return HttpResponse.json(
    { type: `urn:eventflow:problems:${slug}`, title, status },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** GET /api/v1/me that only accepts `Bearer <validToken>`. */
export function meHandler(validToken: string) {
  return http.get(`${API}/api/v1/me`, ({ request }) =>
    request.headers.get('Authorization') === `Bearer ${validToken}`
      ? HttpResponse.json(demoUser)
      : problem(401, 'Unauthorized'),
  )
}

/**
 * Watches `fetch` (calls still go through to MSW) so tests can check the `credentials` mode the client
 * chose: MSW's Node interceptor does not carry RequestInit.credentials onto the intercepted Request.
 */
export function watchFetch() {
  const spy = vi.spyOn(globalThis, 'fetch')
  return {
    credentialsFor(pathSuffix: string): RequestCredentials | undefined {
      const call = spy.mock.calls.find(([input]) => urlOf(input).endsWith(pathSuffix))
      return call?.[1]?.credentials
    },
  }
}

function urlOf(input: RequestInfo | URL): string {
  if (typeof input === 'string') return input
  return input instanceof URL ? input.href : input.url
}
