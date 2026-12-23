import { z } from 'zod'
import { apiRequest, refreshAccessToken, tokenResponseSchema } from '@/lib/api-client'
import { hasSessionHint, useAuthStore } from '@/stores/auth-store'

// Must match the API's password policy (EventFlow.Infrastructure.Auth.PasswordPolicy).
export const PASSWORD_POLICY_MESSAGE =
  'Use at least 10 characters and at least 3 of: lowercase letters, uppercase letters, digits, symbols.'

export function countCharacterClasses(password: string): number {
  return [/\p{Ll}/u, /\p{Lu}/u, /\p{Nd}/u, /[^\p{L}\p{Nd}]/u].filter((pattern) => pattern.test(password)).length
}

export const newPasswordSchema = z
  .string()
  .min(10, PASSWORD_POLICY_MESSAGE)
  .max(128, 'Use at most 128 characters.')
  .refine((password) => countCharacterClasses(password) >= 3, PASSWORD_POLICY_MESSAGE)

export const emailSchema = z
  .string()
  .trim()
  .min(1, 'Enter your e-mail address.')
  .pipe(z.email('Enter a valid e-mail address.'))

export const meResponseSchema = z.object({
  id: z.string(),
  email: z.string(),
  firstName: z.string(),
  lastName: z.string(),
  timeZone: z.string(),
  roles: z.array(z.string()),
  permissions: z.array(z.string()),
})

export type MeResponse = z.infer<typeof meResponseSchema>

const messageResponseSchema = z.object({ message: z.string() })

export async function login(email: string, password: string): Promise<void> {
  const data = await apiRequest('/api/v1/auth/login', {
    method: 'POST',
    body: { email, password },
    anonymous: true,
  })
  const token = tokenResponseSchema.parse(data)
  useAuthStore.getState().setSession(token.accessToken, token.accessTokenExpiresAt)
}

export interface RegisterInput {
  email: string
  password: string
  firstName: string
  lastName: string
  timeZone: string | null
}

export async function register(input: RegisterInput): Promise<string> {
  const data = await apiRequest('/api/v1/auth/register', { method: 'POST', body: input, anonymous: true })
  return messageResponseSchema.parse(data).message
}

export async function confirmEmail(userId: string, token: string): Promise<void> {
  await apiRequest('/api/v1/auth/confirm-email', { method: 'POST', body: { userId, token }, anonymous: true })
}

export async function forgotPassword(email: string): Promise<string> {
  const data = await apiRequest('/api/v1/auth/forgot-password', { method: 'POST', body: { email }, anonymous: true })
  return messageResponseSchema.parse(data).message
}

export async function resetPassword(userId: string, token: string, newPassword: string): Promise<void> {
  await apiRequest('/api/v1/auth/reset-password', {
    method: 'POST',
    body: { userId, token, newPassword },
    anonymous: true,
  })
}

export async function getMe(signal?: AbortSignal): Promise<MeResponse> {
  return meResponseSchema.parse(await apiRequest('/api/v1/me', { signal }))
}

/**
 * Ends this device's session (or every session) at the API, then forgets the access token. The local
 * session is cleared even if the API call fails, so the user is never left signed in on this page.
 */
export async function logout(everywhere = false): Promise<void> {
  try {
    await apiRequest(everywhere ? '/api/v1/auth/logout-all' : '/api/v1/auth/logout', { method: 'POST' })
  } finally {
    useAuthStore.getState().clearSession('signed-out')
  }
}

let restoring: Promise<void> | null = null

/**
 * Silent refresh on app load: if the browser holds a valid refresh cookie, this signs the user in again
 * without a password. Safe to call more than once (React StrictMode runs effects twice).
 */
export function restoreSession(): Promise<void> {
  if (!hasSessionHint()) {
    // Nobody signed in in this browser: skip the request that could only answer 401 (and show up as a console error).
    useAuthStore.getState().clearSession(null)
    restoring ??= Promise.resolve()
    return restoring
  }
  restoring ??= refreshAccessToken()
    .then((refreshed) => {
      if (!refreshed) useAuthStore.getState().clearSession(null)
    })
    .catch(() => {
      // Could not reach the server (or the request was aborted by a navigation): not proof that the session ended.
      useAuthStore.getState().clearSession(null, { keepHint: true })
    })
  return restoring
}

/** Test hook: lets each test start with a fresh app-load state. */
export function resetRestoreSessionForTests(): void {
  restoring = null
}

const RETURN_TO_FALLBACK = '/me'

/** Only same-app paths: rejects absolute URLs and protocol-relative `//host` (open redirect). */
export function safeReturnTo(value: string | null): string {
  if (!value?.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) return RETURN_TO_FALLBACK
  return value
}
