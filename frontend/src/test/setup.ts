import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterAll, afterEach, beforeAll, vi } from 'vitest'
import { resetRestoreSessionForTests } from '@/features/auth/api'
import { useAuthStore } from '@/stores/auth-store'
import { server } from '@/test/msw-server'

beforeAll(() => {
  server.listen({ onUnhandledFrame: 'error' })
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
