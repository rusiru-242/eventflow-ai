import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterAll, afterEach, beforeAll, vi } from 'vitest'
import { preloadAllRoutes } from '@/app/route-modules'
import { resetRestoreSessionForTests } from '@/features/auth/api'
import { useAuthStore } from '@/stores/auth-store'
import { server } from '@/test/msw-server'

beforeAll(async () => {
  server.listen({ onUnhandledFrame: 'error' })
  // Routes are lazy chunks. Loading them up front lets tests render pages synchronously, as users see them
  // after the chunk has been fetched.
  await preloadAllRoutes()
})

afterEach(() => {
  cleanup()
  server.resetHandlers()
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
  vi.restoreAllMocks()
  useAuthStore.setState(useAuthStore.getInitialState(), true)
  resetRestoreSessionForTests()
  localStorage.clear()
  sessionStorage.clear()
})

afterAll(() => {
  server.close()
})
