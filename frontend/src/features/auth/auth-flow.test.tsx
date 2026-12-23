import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { countCharacterClasses, safeReturnTo } from '@/features/auth/api'
import { useAuthStore } from '@/stores/auth-store'
import { demoUser, meHandler, problem, tokenBody, watchFetch } from '@/test/auth-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'

function signedOut() {
  useAuthStore.getState().clearSession(null)
}

describe('Login', () => {
  it('signs in, keeps the token in memory only and opens the return page', async () => {
    signedOut()
    const fetches = watchFetch()
    let loginBody: unknown
    server.use(
      http.post(`${API}/api/v1/auth/login`, async ({ request }) => {
        loginBody = await request.json()
        return HttpResponse.json(tokenBody('access-1'))
      }),
      meHandler('access-1'),
    )
    const user = userEvent.setup()
    const { router } = renderApp('/login?returnTo=%2Fme')

    await user.type(screen.getByLabelText('E-mail'), demoUser.email)
    await user.type(screen.getByLabelText('Password'), 'Correct-Horse-1')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByText(demoUser.email)).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/me')
    expect(loginBody).toEqual({ email: demoUser.email, password: 'Correct-Horse-1' })
    expect(fetches.credentialsFor('/api/v1/auth/login')).toBe('include')
    expect(useAuthStore.getState().accessToken).toBe('access-1')
    expect(Object.fromEntries(Object.entries(localStorage))).toEqual({ 'eventflow.session-hint': '1' }) // a hint, never a token
    expect(sessionStorage.length).toBe(0)
  })

  it('shows the API error and stays signed out when the credentials are wrong', async () => {
    signedOut()
    server.use(http.post(`${API}/api/v1/auth/login`, () => problem(401, 'Invalid email or password.')))
    const user = userEvent.setup()
    const { router } = renderApp('/login')

    await user.type(screen.getByLabelText('E-mail'), demoUser.email)
    await user.type(screen.getByLabelText('Password'), 'wrong-password')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid email or password.')
    expect(router.state.location.pathname).toBe('/login')
    expect(useAuthStore.getState()).toMatchObject({ status: 'anonymous', accessToken: null })
  })

  it('explains that the e-mail address must be confirmed first', async () => {
    signedOut()
    server.use(
      http.post(`${API}/api/v1/auth/login`, () =>
        problem(403, 'Confirm your e-mail address before signing in.', 'email-not-confirmed'),
      ),
    )
    const user = userEvent.setup()
    renderApp('/login')

    await user.type(screen.getByLabelText('E-mail'), demoUser.email)
    await user.type(screen.getByLabelText('Password'), 'Correct-Horse-1')
    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/confirm your e-mail address/i)
  })

  it('validates the form before calling the API', async () => {
    signedOut()
    const user = userEvent.setup()
    renderApp('/login')

    await user.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByText('Enter your e-mail address.')).toBeInTheDocument()
    expect(screen.getByText('Enter your password.')).toBeInTheDocument()
  })
})

describe('Session', () => {
  it('does not call the API at all on app load when no session hint exists (no 401 in the console)', async () => {
    let refreshCalls = 0
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, () => {
        refreshCalls += 1
        return problem(401, 'The session has ended. Sign in again.')
      }),
    )

    const { router } = renderApp('/me', { bootstrap: true })

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
    expect(refreshCalls).toBe(0)
  })

  it('restores the session silently on app load with ONE refresh, even under StrictMode', async () => {
    localStorage.setItem('eventflow.session-hint', '1')
    let refreshCalls = 0
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, () => {
        refreshCalls += 1
        return HttpResponse.json(tokenBody('restored'))
      }),
      meHandler('restored'),
    )

    renderApp('/me', { bootstrap: true })

    expect(await screen.findByText(demoUser.email)).toBeInTheDocument()
    expect(refreshCalls).toBe(1)
  })

  it('sends a visitor without a session to sign-in, keeping the return path (stale hint: one refresh answers 401, the hint is cleared)', async () => {
    localStorage.setItem('eventflow.session-hint', '1')
    server.use(http.post(`${API}/api/v1/auth/refresh`, () => problem(401, 'The session has ended. Sign in again.')))

    const { router } = renderApp('/me', { bootstrap: true })

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
    expect(router.state.location.search).toBe('?returnTo=%2Fme')
    expect(localStorage.getItem('eventflow.session-hint')).toBeNull()
  })

  it('keeps the hint when the refresh cannot be answered (network error), so the next page load tries again', async () => {
    localStorage.setItem('eventflow.session-hint', '1')
    server.use(http.post(`${API}/api/v1/auth/refresh`, () => HttpResponse.error()))

    const { router } = renderApp('/me', { bootstrap: true })

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
    expect(localStorage.getItem('eventflow.session-hint')).toBe('1')
  })

  it('redirects to sign-in when the refresh fails during use', async () => {
    useAuthStore.getState().setSession('expired', '2020-01-01T00:00:00Z')
    server.use(
      http.post(`${API}/api/v1/auth/refresh`, () => problem(401, 'The session has ended. Sign in again.')),
      meHandler('never-valid'),
    )

    const { router } = renderApp('/me')

    expect(await screen.findByText('Your session has ended. Sign in again.')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })
})

describe('Logout', () => {
  it('ends the session at the API, forgets the token and returns to sign-in', async () => {
    useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
    const fetches = watchFetch()
    let logoutAuthorization: string | null = null
    server.use(
      meHandler('access-1'),
      http.post(`${API}/api/v1/auth/logout`, ({ request }) => {
        logoutAuthorization = request.headers.get('Authorization')
        return new HttpResponse(null, { status: 204 })
      }),
    )
    const user = userEvent.setup()
    const { router } = renderApp('/me')

    await screen.findByText(demoUser.email)
    await user.click(screen.getByRole('button', { name: 'Sign out' }))

    expect(await screen.findByText('You have signed out.')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
    expect(logoutAuthorization).toBe('Bearer access-1')
    expect(fetches.credentialsFor('/api/v1/auth/logout')).toBe('include')
    expect(useAuthStore.getState()).toMatchObject({ status: 'anonymous', accessToken: null })
  })

  it('still signs out locally when the API cannot be reached', async () => {
    useAuthStore.getState().setSession('access-1', '2030-01-01T00:00:00Z')
    server.use(
      meHandler('access-1'),
      http.post(`${API}/api/v1/auth/logout-all`, () => HttpResponse.error()),
    )
    const user = userEvent.setup()
    renderApp('/me')

    await screen.findByText(demoUser.email)
    await user.click(screen.getByRole('button', { name: 'Sign out everywhere' }))

    await waitFor(() => {
      expect(useAuthStore.getState().accessToken).toBeNull()
    })
  })
})

describe('Registration and password reset', () => {
  it('registers with the browser time zone and shows the check-your-e-mail page', async () => {
    signedOut()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/auth/register`, async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({ message: 'If the details are valid, we have sent an e-mail.' }, { status: 202 })
      }),
    )
    const user = userEvent.setup()
    const { router } = renderApp('/register')

    await user.type(screen.getByLabelText('First name'), 'Ada')
    await user.type(screen.getByLabelText('Last name'), 'Lovelace')
    await user.type(screen.getByLabelText('E-mail'), 'ada@example.test')
    await user.type(screen.getByLabelText('Password'), 'Analytical-Engine-1')
    await user.type(screen.getByLabelText('Confirm password'), 'Analytical-Engine-1')
    await user.click(screen.getByRole('button', { name: 'Create account' }))

    expect(await screen.findByRole('heading', { name: 'Check your e-mail' })).toBeInTheDocument()
    expect(screen.getByText('ada@example.test')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/register/check-email')
    expect(body).toMatchObject({ email: 'ada@example.test', firstName: 'Ada', lastName: 'Lovelace' })
    expect(body).not.toHaveProperty('confirmPassword')
  })

  it('rejects a weak password before calling the API', async () => {
    signedOut()
    const user = userEvent.setup()
    renderApp('/register')

    await user.type(screen.getByLabelText('Password'), 'alllowercase')
    await user.click(screen.getByRole('button', { name: 'Create account' }))

    expect(await screen.findAllByText(/at least 3 of/)).not.toHaveLength(0)
  })

  it('shows the same message for forgot-password whatever the account', async () => {
    signedOut()
    server.use(
      http.post(`${API}/api/v1/auth/forgot-password`, () =>
        HttpResponse.json({ message: 'If the details are valid, we have sent an e-mail.' }, { status: 202 }),
      ),
    )
    const user = userEvent.setup()
    renderApp('/forgot-password')

    await user.type(screen.getByLabelText('E-mail'), 'nobody@example.test')
    await user.click(screen.getByRole('button', { name: 'Send reset link' }))

    expect(await screen.findByRole('status')).toHaveTextContent('If the details are valid, we have sent an e-mail.')
  })

  it('resets the password with the token from the link', async () => {
    signedOut()
    let body: unknown
    server.use(
      http.post(`${API}/api/v1/auth/reset-password`, async ({ request }) => {
        body = await request.json()
        return new HttpResponse(null, { status: 204 })
      }),
    )
    const user = userEvent.setup()
    renderApp(`/reset-password?userId=${demoUser.id}&token=abc_DEF-123`)

    await user.type(screen.getByLabelText('New password'), 'Brand-New-Pass-9')
    await user.type(screen.getByLabelText('Confirm new password'), 'Brand-New-Pass-9')
    await user.click(screen.getByRole('button', { name: 'Set new password' }))

    expect(await screen.findByRole('heading', { name: 'Password changed' })).toBeInTheDocument()
    expect(body).toEqual({ userId: demoUser.id, token: 'abc_DEF-123', newPassword: 'Brand-New-Pass-9' })
  })

  it('confirms the e-mail address from the link exactly once', async () => {
    signedOut()
    let calls = 0
    server.use(
      http.post(`${API}/api/v1/auth/confirm-email`, () => {
        calls += 1
        return new HttpResponse(null, { status: 204 })
      }),
    )

    renderApp(`/confirm-email?userId=${demoUser.id}&token=tok`)

    expect(await screen.findByRole('heading', { name: 'E-mail confirmed' })).toBeInTheDocument()
    expect(calls).toBe(1)
  })
})

describe('Helpers', () => {
  it('only allows same-app return paths', () => {
    expect(safeReturnTo('/me?tab=1')).toBe('/me?tab=1')
    expect(safeReturnTo('//evil.example')).toBe('/me')
    expect(safeReturnTo('/\\evil.example')).toBe('/me')
    expect(safeReturnTo('https://evil.example')).toBe('/me')
    expect(safeReturnTo(null)).toBe('/me')
  })

  it('counts character classes like the API', () => {
    expect(countCharacterClasses('abcdefghij')).toBe(1)
    expect(countCharacterClasses('Abcdefghi1')).toBe(3)
    expect(countCharacterClasses('Ab1!')).toBe(4)
  })
})
