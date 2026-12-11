/**
 * Typed access to build-time environment variables.
 * Only VITE_* variables are exposed to the browser — never put secrets in them.
 */
const rawApiBaseUrl: unknown = import.meta.env.VITE_API_BASE_URL

export const env = {
  apiBaseUrl: typeof rawApiBaseUrl === 'string' && rawApiBaseUrl.length > 0 ? rawApiBaseUrl.replace(/\/+$/, '') : '',
} as const
