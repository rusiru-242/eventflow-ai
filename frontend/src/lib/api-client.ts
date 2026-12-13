import { z } from 'zod'
import { env } from '@/lib/env'
import { useAuthStore } from '@/stores/auth-store'

export type FieldErrors = Record<string, string[]>

export class ApiError extends Error {
  readonly status: number | undefined
  /** The ProblemDetails `type`, e.g. `urn:eventflow:problems:email-not-confirmed`. */
  readonly problemType: string | undefined
  /** Validation errors keyed by camelCase field name. */
  readonly fieldErrors: FieldErrors
  /** From the Retry-After header of a 429 response. */
  readonly retryAfterSeconds: number | undefined
  /** The ProblemDetails `detail`, when the API sent one. */
  readonly detail: string | undefined

  constructor(
    message: string,
    status?: number,
    details: { problemType?: string; fieldErrors?: FieldErrors; retryAfterSeconds?: number; detail?: string } = {},
  ) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.problemType = details.problemType
    this.fieldErrors = details.fieldErrors ?? {}
    this.retryAfterSeconds = details.retryAfterSeconds
    this.detail = details.detail
  }

  /** True for the EventFlow problem type with this slug. */
  is(slug: string): boolean {
    return this.problemType === `urn:eventflow:problems:${slug}`
  }
}

export const AUTH_PATH = '/api/v1/auth/'
const REFRESH_PATH = `${AUTH_PATH}refresh`

export const tokenResponseSchema = z.object({
  accessToken: z.string().min(1),
  accessTokenExpiresAt: z.string(),
  tokenType: z.string(),
})

export type TokenResponse = z.infer<typeof tokenResponseSchema>

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  body?: unknown
  signal?: AbortSignal
  /**
   * An anonymous endpoint (login, register, refresh, ...): no access token is attached and a 401
   * is returned to the caller instead of starting a refresh.
   */
  anonymous?: boolean
  /** Extra request headers, such as `Idempotency-Key` or `If-Match`. */
  headers?: Record<string, string>
}

/** A response body with the response headers (for `ETag`, `Location`, `Idempotent-Replayed`). */
export interface ApiResponse<T> {
  data: T
  headers: Headers
}

const problemSchema = z.object({
  title: z.string().optional(),
  detail: z.string().optional(),
  type: z.string().optional(),
  errors: z.record(z.string(), z.array(z.string())).optional(),
})

/**
 * JSON client for the EventFlow API. All web traffic goes through the ASP.NET Core API.
 *
 * - The access token comes from memory (the auth store) and is sent as a Bearer token.
 * - Cookies are sent only to /api/v1/auth/*, the only path the HttpOnly refresh cookie is scoped to.
 * - On a 401 the client refreshes the session once (shared by all concurrent requests) and retries the
 *   request once. If the refresh is rejected the session is cleared, which sends protected pages to sign-in.
 */
export async function apiRequest<T = unknown>(path: string, options: RequestOptions = {}): Promise<T> {
  return (await apiRequestWithHeaders<T>(path, options)).data
}

/** Like {@link apiRequest}, but also returns the response headers. */
export async function apiRequestWithHeaders<T = unknown>(
  path: string,
  options: RequestOptions = {},
): Promise<ApiResponse<T>> {
  const response = await sendWithRefresh(path, options)
  return { data: await readResponse<T>(response), headers: response.headers }
}

/** A file from the API (such as a CSV export): its bytes and the name from Content-Disposition. */
export interface ApiFile {
  blob: Blob
  fileName: string | undefined
}

/** Downloads a non-JSON response with the same session handling as {@link apiRequest}; errors are ApiErrors. */
export async function apiDownload(path: string, options: Omit<RequestOptions, 'body'> = {}): Promise<ApiFile> {
  const response = await sendWithRefresh(path, options)
  if (!response.ok) {
    await readResponse(response)
  }
  const disposition = response.headers.get('Content-Disposition') ?? ''
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)
  return { blob: await response.blob(), fileName: match?.[1] ? decodeURIComponent(match[1]) : undefined }
}

async function sendWithRefresh(path: string, options: RequestOptions): Promise<Response> {
  const tokenUsed = useAuthStore.getState().accessToken
  let response = await send(path, options)

  if (response.status === 401 && !options.anonymous) {
    const current = useAuthStore.getState().accessToken
    // If another request already refreshed while this one was in flight, retry with the new token.
    if ((current !== null && current !== tokenUsed) || (await refreshAccessToken())) {
      response = await send(path, options)
    } else {
      useAuthStore.getState().clearSession('expired')
    }
  }
  return response
}

/** GET convenience wrapper used by the system feature. */
export function apiGet<T = unknown>(path: string, init?: { signal?: AbortSignal }): Promise<T> {
  return apiRequest<T>(path, { signal: init?.signal })
}

let refreshInFlight: Promise<boolean> | null = null

/**
 * Exchanges the refresh cookie for a new access token. Concurrent callers share one request: the API
 * rotates the refresh token on every use and treats a second use of the same token as theft, ending the
 * whole session. Across browser tabs the Web Locks API serialises refreshes for the same reason.
 *
 * Resolves `true` when the session was refreshed and `false` when the API rejected it (no session, or it
 * has ended). Rejects with an ApiError if the API cannot be reached.
 */
export function refreshAccessToken(): Promise<boolean> {
  refreshInFlight ??= withRefreshLock(performRefresh).finally(() => {
    refreshInFlight = null
  })
  return refreshInFlight
}

async function withRefreshLock(task: () => Promise<boolean>): Promise<boolean> {
  // `navigator.locks` is missing in older browsers and in jsdom.
  const locks = (globalThis.navigator as Navigator | undefined)?.locks
  return locks ? locks.request('eventflow-auth-refresh', task) : task()
}

async function performRefresh(): Promise<boolean> {
  const response = await send(REFRESH_PATH, { method: 'POST', anonymous: true })
  if (response.status === 401) return false

  const token = tokenResponseSchema.parse(await readResponse(response))
  useAuthStore.getState().setSession(token.accessToken, token.accessTokenExpiresAt)
  return true
}

async function send(path: string, options: RequestOptions): Promise<Response> {
  if (!env.apiBaseUrl) {
    throw new ApiError('VITE_API_BASE_URL is not configured.')
  }

  const headers: Record<string, string> = { Accept: 'application/json', ...options.headers }
  if (options.body !== undefined) headers['Content-Type'] = 'application/json'

  const accessToken = useAuthStore.getState().accessToken
  if (accessToken && !options.anonymous) headers.Authorization = `Bearer ${accessToken}`

  try {
    return await fetch(`${env.apiBaseUrl}${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
      credentials: path.startsWith(AUTH_PATH) ? 'include' : 'same-origin',
      signal: options.signal,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('Unable to reach the EventFlow API.')
  }
}

async function readResponse<T>(response: Response): Promise<T> {
  const isJson = (response.headers.get('Content-Type') ?? '').includes('json')

  if (response.ok) {
    if (response.status === 204 || !isJson) return undefined as T
    return (await response.json()) as T
  }

  const parsed = problemSchema.safeParse(isJson ? await response.json().catch(() => null) : null)
  const problem = parsed.success ? parsed.data : {}
  const retryAfter = Number(response.headers.get('Retry-After'))

  throw new ApiError(problem.title ?? `Request failed with status ${String(response.status)}.`, response.status, {
    problemType: problem.type,
    fieldErrors: problem.errors,
    retryAfterSeconds: Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : undefined,
    detail: problem.detail,
  })
}
