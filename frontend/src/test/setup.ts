import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterAll, afterEach, beforeAll, vi } from 'vitest'
import { preloadAllRoutes } from '@/app/route-modules'
import { resetRestoreSessionForTests } from '@/features/auth/api'
import { useAuthStore } from '@/stores/auth-store'
import { fakeHub } from '@/test/fake-signalr'
import { server } from '@/test/msw-server'

// No test opens a real hub connection: the live notifications client gets the fake (see fake-signalr.ts).
vi.mock('@microsoft/signalr', () => import('@/test/fake-signalr'))

// jsdom has no ResizeObserver; Radix (Switch) measures itself with it.
if (!('ResizeObserver' in globalThis)) {
  Object.assign(globalThis, {
    ResizeObserver: class {
      observe() {}
      unobserve() {}
      disconnect() {}
    },
  })
}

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
  fakeHub.reset()
  localStorage.clear()
  sessionStorage.clear()
})

afterAll(() => {
  server.close()
})
