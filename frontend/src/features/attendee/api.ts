import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ME_QUERY_KEY } from '@/features/auth/session'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { Dashboard } from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'

/** The attendee dashboard in one request. */
export function useDashboard() {
  return useQuery({
    queryKey: queryKeys.dashboard,
    queryFn: ({ signal }) => apiRequest<Dashboard>('/api/v1/me/dashboard', { signal }),
  })
}

export interface ProfileInput {
  firstName: string
  lastName: string
  timeZone: string
}

export function useUpdateProfile() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: ProfileInput) => apiRequest<undefined>('/api/v1/me/profile', { method: 'PUT', body: input }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ME_QUERY_KEY }),
  })
}

/** Changes the password. The API ends every session, so the app signs out locally afterwards. */
export function useChangePassword() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: { currentPassword: string; newPassword: string }) =>
      apiRequest<undefined>('/api/v1/me/change-password', { method: 'POST', body: input }),
    onSuccess: () => {
      queryClient.clear()
      useAuthStore.getState().clearSession('signed-out')
    },
  })
}
