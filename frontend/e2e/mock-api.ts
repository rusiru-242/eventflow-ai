import type { Page, Route } from '@playwright/test'
import { meFor, type RoleName } from '../src/test/role-permissions.ts'

export const API_BASE_URL = 'http://localhost:5000'

interface MockOptions {
  role: RoleName
  /** Start with a valid refresh cookie (the silent refresh on page load succeeds). */
  signedIn?: boolean
}

/**
 * Answers the EventFlow API from the test, like the real one would for a user holding `role`. Anything the
 * app calls that is not listed here gets a 404 ProblemDetails, so a test never reaches a real server.
 *
 * Phase 05 added the event, registration, ticket and check-in endpoints. No page calls them yet, so none are
 * mocked; when a page starts to, add its routes here with bodies typed from `src/lib/api/types.ts`.
 */
export async function mockApi(page: Page, { role, signedIn = false }: MockOptions) {
  const state: { signedIn: boolean; token: string | null; issued: number } = { signedIn, token: null, issued: 0 }
  const unexpected: string[] = []

  const issueToken = () => {
    state.issued += 1
    state.token = `e2e-access-${String(state.issued)}`
    state.signedIn = true
    return { accessToken: state.token, accessTokenExpiresAt: '2030-01-01T00:15:00Z', tokenType: 'Bearer' }
  }

  await page.route(`${API_BASE_URL}/**`, async (route: Route) => {
    const request = route.request()
    const origin = (await request.headerValue('origin')) ?? ''
    const cors = {
      'Access-Control-Allow-Origin': origin,
      'Access-Control-Allow-Credentials': 'true',
      Vary: 'Origin',
    }
    const json = (status: number, body: unknown, contentType = 'application/json') =>
      route.fulfill({ status, headers: { ...cors, 'Content-Type': contentType }, body: JSON.stringify(body) })
    const problem = (status: number, title: string) =>
      json(status, { type: 'about:blank', title, status }, 'application/problem+json')

    const path = new URL(request.url()).pathname
    const method = request.method()

    if (method === 'OPTIONS') {
      return route.fulfill({
        status: 204,
        headers: {
          ...cors,
          'Access-Control-Allow-Methods': 'GET, POST, PUT, PATCH, DELETE',
          'Access-Control-Allow-Headers': 'authorization, content-type',
        },
      })
    }

    const authorized = state.token !== null && (await request.headerValue('authorization')) === `Bearer ${state.token}`

    switch (`${method} ${path}`) {
      case 'GET /api/v1/ping':
        return json(200, { status: 'ok', version: 'e2e', timestampUtc: new Date().toISOString() })
      case 'POST /api/v1/auth/login':
        return json(200, issueToken())
      case 'POST /api/v1/auth/refresh':
        return state.signedIn ? json(200, issueToken()) : problem(401, 'Unauthorized')
      case 'POST /api/v1/auth/logout':
      case 'POST /api/v1/auth/logout-all':
        state.signedIn = false
        state.token = null
        return route.fulfill({ status: 204, headers: cors })
      case 'GET /api/v1/me':
        return authorized ? json(200, meFor(role)) : problem(401, 'Unauthorized')
      default:
        unexpected.push(`${method} ${path}`)
        return problem(404, 'Not Found')
    }
  })

  return { unexpected }
}

/** Collects Content-Security-Policy violations and uncaught errors on the page. */
export function watchProblems(page: Page) {
  const problems: string[] = []
  page.on('console', (message) => {
    if (message.type() === 'error' && /Content Security Policy|Refused to/i.test(message.text())) {
      problems.push(message.text())
    }
  })
  page.on('pageerror', (error) => problems.push(error.message))
  return problems
}

export async function signIn(page: Page, role: RoleName) {
  await page.getByLabel('E-mail').fill(meFor(role).email)
  await page.getByLabel('Password').fill('Correct-Horse-1')
  await page.getByRole('button', { name: 'Sign in' }).click()
}
