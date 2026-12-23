import { randomUUID } from 'node:crypto'
import { account, assertAllowedTarget, type QaSlot } from './qa-config.ts'

export interface ApiResult<T = unknown> {
  status: number
  body: T
  headers: Headers
  text: string
}

const tokens = new Map<QaSlot, string>()

/** Calls the API through the same origin the browser uses (the gateway). Passwords are used only to sign in and are never logged. */
export async function call<T = unknown>(
  method: string,
  path: string,
  options: { slot?: QaSlot; body?: unknown; headers?: Record<string, string>; anonymous?: boolean } = {},
): Promise<ApiResult<T>> {
  const base = assertAllowedTarget()
  const headers: Record<string, string> = { Accept: 'application/json', ...options.headers }
  if (options.slot && !options.anonymous) headers.Authorization = `Bearer ${await tokenFor(options.slot)}`
  if (options.body !== undefined) headers['Content-Type'] = 'application/json'
  if (method === 'POST' && !headers['Idempotency-Key']) headers['Idempotency-Key'] = randomUUID()
  const response = await fetch(new URL(path, base), {
    method,
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
    redirect: 'manual',
  })
  const text = await response.text()
  let body: unknown
  try {
    body = text ? JSON.parse(text) : null
  } catch {
    body = null
  }
  return { status: response.status, body: body as T, headers: response.headers, text }
}

export async function tokenFor(slot: QaSlot): Promise<string> {
  const cached = tokens.get(slot)
  if (cached) return cached
  const who = account(slot)
  const result = await call<{ accessToken?: string }>('POST', '/api/v1/auth/login', {
    anonymous: true,
    body: { email: who.email, password: who.password },
  })
  if (result.status !== 200 || !result.body.accessToken) {
    throw new Error(
      `The ${slot} QA account could not sign in (HTTP ${String(result.status)}). Were the QA users created for THIS database, and not disabled?`,
    )
  }
  tokens.set(slot, result.body.accessToken)
  return result.body.accessToken
}

export function forgetTokens(): void {
  tokens.clear()
}

/** Throws unless the status is one of `expected`; the message has the status and the problem type, never a body that could hold secrets. */
export function expectStatus(result: ApiResult, expected: number | number[], what: string): void {
  const list = Array.isArray(expected) ? expected : [expected]
  if (!list.includes(result.status)) {
    const problem = (result.body as { type?: string; title?: string } | null) ?? {}
    throw new Error(
      `${what}: HTTP ${String(result.status)} (expected ${list.join('/')}) ${problem.type ?? ''} ${problem.title ?? ''}`.trim(),
    )
  }
}

export function iso(date: Date): string {
  return date.toISOString()
}

/** List endpoints answer either a plain array or a paged `{ items }` body; this returns the rows of both. */
export function rows<T>(body: unknown): T[] {
  if (Array.isArray(body)) return body as T[]
  const items = (body as { items?: unknown } | null)?.items
  return Array.isArray(items) ? (items as T[]) : []
}
