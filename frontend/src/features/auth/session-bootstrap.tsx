import { useEffect, type ReactNode } from 'react'
import { restoreSession } from '@/features/auth/api'

/** Runs the silent refresh once when the app loads, then renders the app. */
export function SessionBootstrap({ children }: { children: ReactNode }) {
  useEffect(() => {
    void restoreSession()
  }, [])

  return children
}
