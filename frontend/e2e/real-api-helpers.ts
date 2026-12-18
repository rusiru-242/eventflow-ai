import { expect, type APIRequestContext, type Page } from '@playwright/test'

/**
 * Shared helpers of the real-API specs (playwright.real-api.config.ts). Logins are rate-limited (a handful a minute), so
 * tokens are cached per process and a "Too many attempts" answer waits out the window and tries again instead of
 * failing the spec. Holds and bookings accumulate on the database between runs: start every run from a fresh one
 * (scripts/dev/real-api-db.ps1 -Action Reset, see docs/UI_DESIGN_SYSTEM.md "Repeatable real-API runs").
 */
export const password = process.env.REAL_API_PASSWORD ?? ''
export const apiUrl = process.env.REAL_API_URL ?? 'http://localhost:5090'

const RATE_LIMIT_WAIT_MS = 62_000

export async function signIn(page: Page, user: string, landing: RegExp) {
  for (let attempt = 0; attempt < 3; attempt++) {
    await page.goto('/login')
    await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
    await page.getByLabel('Password').fill(password)
    await page.getByRole('button', { name: 'Sign in' }).click()
    const limited = page.getByText(/Too many attempts/)
    const arrived = page
      .waitForURL(landing, { timeout: 8_000 })
      .then(() => true)
      .catch(() => false)
    if (await arrived) return
    if (await limited.isVisible()) {
      await page.waitForTimeout(RATE_LIMIT_WAIT_MS)
      continue
    }
    break
  }
  await expect(page).toHaveURL(landing)
}

const tokens = new Map<string, string>()

export async function token(request: APIRequestContext, user: string): Promise<string> {
  const known = tokens.get(user)
  if (known) return known
  for (let attempt = 0; attempt < 3; attempt++) {
    const login = await request.post(`${apiUrl}/api/v1/auth/login`, {
      data: { email: `${user}@eventflow.test`, password },
    })
    if (login.status() === 429) {
      await new Promise((resolve) => setTimeout(resolve, RATE_LIMIT_WAIT_MS))
      continue
    }
    expect(login.status()).toBe(200)
    const value = ((await login.json()) as { accessToken: string }).accessToken
    tokens.set(user, value)
    return value
  }
  throw new Error(`Login for ${user} stayed rate-limited.`)
}
