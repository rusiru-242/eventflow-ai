import { create } from 'zustand'

/**
 * `unknown` until the silent refresh on app load has finished; then `authenticated` or `anonymous`.
 */
export type SessionStatus = 'unknown' | 'authenticated' | 'anonymous'

/** Why the last session ended, so the sign-in page can say so. */
export type SessionEndReason = 'expired' | 'signed-out'

interface AuthState {
  status: SessionStatus
  /** The short-lived access token. Kept in memory only: never in localStorage or sessionStorage. */
  accessToken: string | null
  accessTokenExpiresAt: string | null
  endReason: SessionEndReason | null
  setSession: (accessToken: string, accessTokenExpiresAt: string) => void
  /** Forget the access token. The refresh token is an HttpOnly cookie that only the API can clear. */
  clearSession: (reason: SessionEndReason | null) => void
}

export const useAuthStore = create<AuthState>()((set) => ({
  status: 'unknown',
  accessToken: null,
  accessTokenExpiresAt: null,
  endReason: null,
  setSession: (accessToken, accessTokenExpiresAt) => {
    set({ status: 'authenticated', accessToken, accessTokenExpiresAt, endReason: null })
  },
  clearSession: (reason) => {
    set({ status: 'anonymous', accessToken: null, accessTokenExpiresAt: null, endReason: reason })
  },
}))
