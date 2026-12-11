import { http, HttpResponse } from 'msw'
import type { MeResponse } from '@/features/auth/api'
import { API } from '@/test/msw-server'
import { meFor, type RoleName } from '@/test/role-permissions'

export { meFor, ROLE_NAMES, ROLE_PERMISSIONS, type RoleName } from '@/test/role-permissions'

/** GET /api/v1/me answering as `role`. */
export function meAs(role: RoleName) {
  const body: MeResponse = meFor(role)
  return http.get(`${API}/api/v1/me`, () => HttpResponse.json(body))
}
