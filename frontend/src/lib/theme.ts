import { create } from 'zustand'

/**
 * Light/dark theme. The choice is a UI preference stored in localStorage (never auth data). It is written only
 * when the user picks a theme; until then the operating-system setting applies.
 * public/theme-init.js applies the same logic before React loads, so there is no flash of the wrong theme.
 */
export type ThemePreference = 'light' | 'dark' | 'system'
export type ResolvedTheme = 'light' | 'dark'

export const THEME_STORAGE_KEY = 'eventflow.theme'

function systemTheme(): ResolvedTheme {
  return typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-color-scheme: dark)').matches
    ? 'dark'
    : 'light'
}

function readStoredPreference(): ThemePreference {
  try {
    const stored = localStorage.getItem(THEME_STORAGE_KEY)
    return stored === 'light' || stored === 'dark' ? stored : 'system'
  } catch {
    return 'system'
  }
}

export function resolveTheme(preference: ThemePreference): ResolvedTheme {
  return preference === 'system' ? systemTheme() : preference
}

function applyTheme(resolved: ResolvedTheme) {
  document.documentElement.classList.toggle('dark', resolved === 'dark')
}

interface ThemeState {
  preference: ThemePreference
  resolved: ResolvedTheme
  setPreference: (preference: ThemePreference) => void
  /** Re-reads the system setting (called when it changes). */
  syncSystem: () => void
}

export const useThemeStore = create<ThemeState>()((set, get) => {
  const preference = readStoredPreference()
  return {
    preference,
    resolved: resolveTheme(preference),
    setPreference: (next) => {
      try {
        if (next === 'system') localStorage.removeItem(THEME_STORAGE_KEY)
        else localStorage.setItem(THEME_STORAGE_KEY, next)
      } catch {
        // Storage can be unavailable (private mode); the choice then lasts for this page only.
      }
      const resolved = resolveTheme(next)
      applyTheme(resolved)
      set({ preference: next, resolved })
    },
    syncSystem: () => {
      if (get().preference !== 'system') return
      const resolved = systemTheme()
      applyTheme(resolved)
      set({ resolved })
    },
  }
})

/** Keeps the page in sync with the store and the OS setting. Call once at start-up. */
export function startThemeSync(): () => void {
  applyTheme(useThemeStore.getState().resolved)
  if (typeof window.matchMedia !== 'function') return () => undefined
  const query = window.matchMedia('(prefers-color-scheme: dark)')
  const onChange = () => {
    useThemeStore.getState().syncSystem()
  }
  query.addEventListener('change', onChange)
  return () => {
    query.removeEventListener('change', onChange)
  }
}
