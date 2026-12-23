import { expect, test } from '@playwright/test'
import { call } from './qa-api.ts'
import { account, assertAllowedTarget, writesAllowed } from './qa-config.ts'

/** The same-origin gateway (ADR 0013): cookie refresh, SignalR, HSTS and rate limiting through the one public origin. */
test.describe('gateway', () => {
  test('sign-in survives a reload: the refresh cookie is first-party, HttpOnly, path-limited and SameSite=Strict', async ({
    page,
    context,
  }) => {
    const who = account('attendee')
    await page.goto('/login')
    await page.getByLabel('E-mail').fill(who.email)
    await page.getByLabel('Password').fill(who.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page).toHaveURL(/\/app$/)

    await page.reload()
    await expect(page).toHaveURL(/\/app$/)
    await expect(page.getByRole('navigation', { name: 'Attendee navigation' })).toBeVisible()

    const cookies = await context.cookies()
    const refresh = cookies.find((c) => c.path.startsWith('/api/v1/auth'))
    expect(refresh, 'a refresh cookie scoped to /api/v1/auth').toBeTruthy()
    expect(refresh?.httpOnly).toBe(true)
    expect(refresh?.sameSite).toBe('Strict')
    if (assertAllowedTarget().protocol === 'https:') expect(refresh?.secure).toBe(true)
    expect(cookies.every((c) => c.httpOnly || !/refresh|token/i.test(c.name))).toBe(true)
  })

  test('SignalR works through the gateway: negotiate and a WebSocket handshake', async ({ page }) => {
    const who = account('attendee')
    await page.goto('/login')
    await page.getByLabel('E-mail').fill(who.email)
    await page.getByLabel('Password').fill(who.password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page).toHaveURL(/\/app$/)

    const result = await page.evaluate(async () => {
      const refresh = await fetch('/api/v1/auth/refresh', { method: 'POST', credentials: 'include' })
      const token = ((await refresh.json()) as { accessToken: string }).accessToken
      const negotiate = await fetch('/hubs/notifications/negotiate?negotiateVersion=1', {
        method: 'POST',
        headers: { Authorization: `Bearer ${token}` },
      })
      const info = (await negotiate.json()) as {
        connectionToken?: string
        connectionId?: string
        availableTransports?: { transport: string }[]
      }
      const id = info.connectionToken ?? info.connectionId ?? ''
      const scheme = location.protocol === 'https:' ? 'wss' : 'ws'
      const handshake = await new Promise<string>((resolve) => {
        const socket = new WebSocket(
          `${scheme}://${location.host}/hubs/notifications?id=${encodeURIComponent(id)}&access_token=${encodeURIComponent(token)}`,
        )
        const timer = setTimeout(() => {
          resolve('timeout')
        }, 15000)
        socket.onopen = () => {
          socket.send('{"protocol":"json","version":1}\u001e')
        }
        socket.onmessage = (event: MessageEvent<string>) => {
          clearTimeout(timer)
          socket.close()
          resolve(event.data)
        }
        socket.onerror = () => {
          clearTimeout(timer)
          resolve('error')
        }
      })
      return {
        negotiate: negotiate.status,
        transports: (info.availableTransports ?? []).map((t) => t.transport),
        handshake,
      }
    })
    expect(result.negotiate).toBe(200)
    expect(result.transports).toContain('WebSockets')
    expect(result.handshake).toBe('{}\u001e')
  })

  test('HSTS is sent on https', async () => {
    test.skip(
      assertAllowedTarget().protocol !== 'https:',
      'the target is http (a local run): HSTS applies to https only',
    )
    const r = await call('GET', '/api/v1/ping', { anonymous: true })
    expect(r.headers.get('strict-transport-security')).toMatch(/max-age=\d{6,}/)
  })

  test('rate limiting answers 429 with Retry-After on repeated failed sign-ins (writes only: it adds audit rows)', async () => {
    test.skip(!writesAllowed(), 'QA_ALLOW_WRITES=1 needed: failed sign-ins are audited')
    const email = `no-such-user-${String(Date.now())}@eventflow-qa.test`
    let limited: Awaited<ReturnType<typeof call>> | undefined
    for (let i = 0; i < 60 && !limited; i++) {
      const r = await call('POST', '/api/v1/auth/login', {
        anonymous: true,
        body: { email, password: 'Wrong-password-1!' },
      })
      if (r.status === 429) limited = r
    }
    expect(limited, 'a 429 within 60 attempts').toBeTruthy()
    expect(limited?.headers.get('retry-after')).toMatch(/^\d+$/)
  })
})
