import { expect, test } from '@playwright/test'
import { call } from './qa-api.ts'
import { assertAllowedTarget } from './qa-config.ts'

/** READ-ONLY: GETs, anonymous calls and one rejected sign-in. Safe on any allowed host. */
test.describe('API smoke (read-only)', () => {
  test('health: live, ready and ping answer, and tell nothing about the configuration', async () => {
    for (const path of ['/health/live', '/health/ready', '/api/v1/ping']) {
      const r = await call('GET', path, { anonymous: true })
      expect(r.status, path).toBe(200)
      for (const secretLike of [
        'Password=',
        'Username=',
        'Host=',
        'SigningKey',
        'ConnectionString',
        'Bearer ',
        'npgsql',
      ]) {
        expect(r.text.toLowerCase(), `${path} must not describe configuration`).not.toContain(secretLike.toLowerCase())
      }
    }
  })

  test('public events list answers a page', async () => {
    const r = await call<{ items: unknown[]; page: number }>('GET', '/api/v1/events/public?pageSize=5', {
      anonymous: true,
    })
    expect(r.status).toBe(200)
    expect(Array.isArray(r.body.items)).toBe(true)
  })

  test('protected endpoints refuse anonymous callers; unknown routes answer a clean problem', async () => {
    for (const path of ['/api/v1/me', '/api/v1/users', '/api/v1/admin/system-health', '/api/v1/audit-logs']) {
      expect((await call('GET', path, { anonymous: true })).status, path).toBe(401)
    }
    const missing = await call('GET', '/api/v1/this-does-not-exist', { anonymous: true })
    expect([401, 404]).toContain(missing.status)
    for (const leak of ['at EventFlow.', 'Npgsql', 'Exception', 'stack trace']) expect(missing.text).not.toContain(leak)
  })

  test('no demo account can sign in and Swagger is not exposed', async () => {
    const login = await call('POST', '/api/v1/auth/login', {
      anonymous: true,
      body: { email: 'admin@eventflow.test', password: 'Not-the-password-0' },
    })
    expect([401, 429]).toContain(login.status)
    const swagger = await call('GET', '/swagger/v1/swagger.json', { anonymous: true })
    expect([401, 404]).toContain(swagger.status)
  })

  test('the API sends its security headers and no server version', async () => {
    const r = await call('GET', '/api/v1/ping', { anonymous: true })
    for (const header of [
      'x-content-type-options',
      'x-frame-options',
      'referrer-policy',
      'permissions-policy',
      'content-security-policy',
    ]) {
      expect(r.headers.get(header), header).toBeTruthy()
    }
    expect(r.headers.get('server') ?? '').not.toMatch(/\d/)
    if (assertAllowedTarget().protocol === 'https:')
      expect(r.headers.get('strict-transport-security')).toMatch(/max-age=\d+/)
  })

  test('the web app: shell, CSP, SPA fallback, cached hashed assets, no source maps, no localhost', async ({
    request,
  }) => {
    const index = await request.get('/')
    expect(index.status()).toBe(200)
    const html = await index.text()
    expect(html).toContain('id="root"')
    // A bundle built for a local proof legitimately points at localhost; a deployed host never may.
    if (!/^(localhost|127\.0\.0\.1)(:|$)/.test(new URL(String(process.env.QA_BASE_URL)).host))
      expect(html.toLowerCase()).not.toContain('localhost')
    const csp = index.headers()['content-security-policy'] ?? ''
    expect(csp).toContain("frame-ancestors 'none'")
    expect(csp).toContain("default-src 'self'")
    for (const header of ['x-content-type-options', 'x-frame-options', 'referrer-policy', 'permissions-policy']) {
      expect(index.headers()[header], header).toBeTruthy()
    }
    expect((await request.get('/login')).status()).toBe(200)
    expect((await request.get('/some/unknown/page')).status()).toBe(200)
    const asset = /\/assets\/[^"]+\.js/.exec(html)?.[0]
    expect(asset).toBeTruthy()
    const js = await request.get(asset ?? '/')
    expect(js.headers()['cache-control'] ?? '').toContain('immutable')
    expect((await request.get(`${asset ?? ''}.map`)).headers()['content-type'] ?? '').not.toContain('json')
  })
})

test.describe('browser smoke (read-only)', () => {
  test('the public site loads for an anonymous visitor without a console error or a failed request', async ({
    page,
  }) => {
    const problems: string[] = []
    page.on('console', (m) => {
      if (m.type() === 'error') problems.push(`console: ${m.text()}`)
    })
    page.on('pageerror', (e) => problems.push(`pageerror: ${e.message}`))
    page.on('response', (r) => {
      if (r.status() >= 400) problems.push(`http ${String(r.status())} ${r.url()}`)
    })
    for (const path of ['/', '/events', '/about', '/login']) {
      await page.goto(path)
      await expect(page.getByRole('heading', { level: 1 }).first()).toBeVisible()
    }
    await page.goto('/')
    await test
      .info()
      .attach('public-home', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
    expect(problems).toEqual([])
  })
})
