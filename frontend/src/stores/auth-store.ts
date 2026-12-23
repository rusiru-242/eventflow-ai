import { create } from 'zustand'

/**
 * `unknown` until the silent refresh on app load has finished; then `authenticated` or `anonymous`.
 */
export type SessionStatus = 'unknown' | 'authenticated' | 'anonymous'

/** Why the last session ended, so the sign-in page can say so. */
export type SessionEndReason = 'expired' | 'signed-out'

const SESSION_HINT_KEY = 'eventflow.session-hint'

/**
 * A non-secret "this browser signed in" marker. The refresh cookie is HttpOnly, so the page cannot tell whether one exists; without a hint
 * every first visit of an anonymous visitor would POST /auth/refresh and log a 401 in the console. The hint holds no token and grants
 * nothing: the cookie stays the only credential, and a stale hint just costs one refresh that answers 401 and clears the hint.
 */
export function hasSessionHint(): boolean {
  try {
    return globalThis.localStorage.getItem(SESSION_HINT_KEY) === '1'
  } catch {
    return false
  }
}

function writeSessionHint(present: boolean): void {
  try {
    if (present) globalThis.localStorage.setItem(SESSION_HINT_KEY, '1')
    else globalThis.localStorage.removeItem(SESSION_HINT_KEY)
  } catch {
    // Storage blocked (private mode, policy): the app then simply refreshes on every load, as before.
  }
}

interface AuthState {
  status: SessionStatus
  /** The short-lived access token. Kept in memory only: never in localStorage or sessionStorage. */
  accessToken: string | null
  accessTokenExpiresAt: string | null
  endReason: SessionEndReason | null
  setSession: (accessToken: string, accessTokenExpiresAt: string) => void
  /** Forget the access token. The refresh token is an HttpOnly cookie that only the API can clear. */
  /**
   * `keepHint: true` is for a refresh that could not be answered (network error, request aborted by a navigation): the session may
   * still be valid, so the next page load must try again. Every definitive end (401, sign-out, expiry) forgets the hint.
   */
  clearSession: (reason: SessionEndReason | null, options?: { keepHint?: boolean }) => void
}

export const useAuthStore = create<AuthState>()((set) => ({
  status: 'unknown',
  accessToken: null,
  accessTokenExpiresAt: null,
  endReason: null,
  setSession: (accessToken, accessTokenExpiresAt) => {
    writeSessionHint(true)
    set({ status: 'authenticated', accessToken, accessTokenExpiresAt, endReason: null })
  },
  clearSession: (reason, options) => {
    if (options?.keepHint !== true) writeSessionHint(false)
    set({ status: 'anonymous', accessToken: null, accessTokenExpiresAt: null, endReason: reason })
  },
}))
