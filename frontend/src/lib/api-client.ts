import { env } from '@/lib/env'

export class ApiError extends Error {
  readonly status: number | undefined

  constructor(message: string, status?: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

/**
 * Minimal JSON fetch client for the EventFlow API.
 * All web traffic goes through the ASP.NET Core API — never directly to a database or the AI service.
 */
export async function apiGet<T = unknown>(path: string, init?: { signal?: AbortSignal }): Promise<T> {
  if (!env.apiBaseUrl) {
    throw new ApiError('VITE_API_BASE_URL is not configured.')
  }

  let response: Response
  try {
    response = await fetch(`${env.apiBaseUrl}${path}`, {
      method: 'GET',
      headers: { Accept: 'application/json' },
      signal: init?.signal,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('Unable to reach the EventFlow API.')
  }

  if (!response.ok) {
    throw new ApiError(`Request failed with status ${String(response.status)}.`, response.status)
  }

  return (await response.json()) as T
}
