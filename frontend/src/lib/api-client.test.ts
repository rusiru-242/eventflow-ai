import { delay, http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { getMe } from '@/features/auth/api'
import { ApiError, apiRequest } from '@/lib/api-client'
import { useAuthStore } from '@/stores/auth-store'
import { demoUser, meHandler, problem, tokenBody, watchFetch } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'

describe('API client', () => {
  it('sends the in-memory access token as a Bearer token and never stores it in web storage', async () => {
    useAuthStore.getState().setSession('token-1', '2030-01-01T00:00:00Z')
    server.use(meHandler('token-1'))

    await expect(getMe()).resolves.toEqual(demoUser)
    // The only thing kept is the non-secret session hint, never the token.
    expect(Object.fromEntries(Object.entries(localStorage))).toEqual({ 'eventflow.session-hint': '1' })
    expect(sessionStorage.length).toBe(0)
  })

  it('sends cookies to /api/v1/auth/* only', async () => {
    const fetches = watchFetch()
    useAuthStore.getState().setSession('token-1', '2030-01-01T00:00:00Z')
    server.use(
      meHandler('token-1'),
      http.post(`${API}/api/v1/auth/logout`, () => new HttpResponse(null, { status: 204 })),
    )

    await getMe()
    await apiRequest('/api/v1/auth/logout', { method: 'POST' })

    expect(fetches.credentialsFor('/api/v1/me')).toBe('same-origin')
    expect(fetches.credentialsFor('/api/v1/auth/logout')).toBe('include')
  })

  it('makes ONE refresh for two parallel 401s and retries both requests with the new token', async () => {
    const fetches = watchFetch()
    useAuthStore.getState().setSession('expired-token', '2020-01-01T00:00:00Z')
    let refreshCalls = 0
    let meCalls = 0
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, async ({ request }) => {
        refreshCalls += 1
        await delay(30)
        return request.headers.get('Authorization') === null
          ? HttpResponse.json(tokenBody('fresh-token'))
          : problem(400, 'The refresh call must not carry the access token.', 'bad-request')
      }),
      http.get(`${API}/api/v1/me`, ({ request }) => {
        meCalls += 1
        return request.headers.get('Authorization') === 'Bearer fresh-token'
          ? HttpResponse.json(demoUser)
          : problem(401, 'Unauthorized')
      }),
    )

    const [first, second] = await Promise.all([getMe(), getMe()])

    expect(first).toEqual(demoUser)
    expect(second).toEqual(demoUser)
    expect(refreshCalls).toBe(1)
    expect(meCalls).toBe(4) // two 401s, then two retries
    expect(useAuthStore.getState().accessToken).toBe('fresh-token')
    expect(fetches.credentialsFor('/api/v1/auth/refresh')).toBe('include')
  })

  it('clears the session when the refresh is rejected and does not retry again', async () => {
    useAuthStore.getState().setSession('expired-token', '2020-01-01T00:00:00Z')
    let refreshCalls = 0
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, () => {
        refreshCalls += 1
        return problem(401, 'The session has ended. Sign in again.')
      }),
      meHandler('never-valid'),
    )

    const error = await getMe().catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(401)
    expect(refreshCalls).toBe(1)
    expect(useAuthStore.getState()).toMatchObject({ status: 'anonymous', accessToken: null, endReason: 'expired' })
  })

  it('does not refresh for anonymous endpoints such as login', async () => {
    let refreshCalls = 0
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, () => {
        refreshCalls += 1
        return HttpResponse.json(tokenBody('x'))
      }),
      http.post(`${API}/api/v1/auth/login`, () => problem(401, 'Invalid email or password.')),
    )

    await expect(apiRequest('/api/v1/auth/login', { method: 'POST', body: {}, anonymous: true })).rejects.toMatchObject(
      { status: 401, message: 'Invalid email or password.' },
    )
    expect(refreshCalls).toBe(0)
  })

  it('exposes validation errors and Retry-After from ProblemDetails', async () => {
    server.use(
      http.post(`${API}/api/v1/auth/register`, () =>
        HttpResponse.json(
          { title: 'One or more validation errors occurred.', status: 400, errors: { email: ['Bad e-mail.'] } },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
      http.post(`${API}/api/v1/auth/forgot-password`, () =>
        HttpResponse.json(
          { type: 'urn:eventflow:problems:rate-limited', title: 'Too many requests.', status: 429 },
          { status: 429, headers: { 'Content-Type': 'application/problem+json', 'Retry-After': '42' } },
        ),
      ),
    )

    await expect(
      apiRequest('/api/v1/auth/register', { method: 'POST', body: {}, anonymous: true }),
    ).rejects.toMatchObject({
      status: 400,
      fieldErrors: { email: ['Bad e-mail.'] },
    })
    await expect(
      apiRequest('/api/v1/auth/forgot-password', { method: 'POST', body: {}, anonymous: true }),
    ).rejects.toMatchObject({ status: 429, retryAfterSeconds: 42 })
  })
})
