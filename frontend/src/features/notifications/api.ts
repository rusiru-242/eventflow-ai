import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type NotificationsParams } from '@/lib/api/query-keys'
import {
  toQuery,
  type AppNotification,
  type MarkAllRead,
  type NotificationPage,
  type NotificationPreferences,
  type NotificationPreferencesInput,
  type UnreadCount,
} from '@/lib/api/types'
import { useAuthStore } from '@/stores/auth-store'

const BASE = '/api/v1/notifications'

/** The caller's notifications, newest first. */
export function useNotifications(params: NotificationsParams = {}) {
  return useQuery({
    queryKey: queryKeys.notifications.list(params),
    queryFn: ({ signal }) => apiRequest<NotificationPage>(`${BASE}${toQuery({ ...params })}`, { signal }),
  })
}

/**
 * The unread count for the bell. The live connection keeps it current (`unreadCountChanged`); the query is the
 * source when the connection is down, so it also refreshes when the window regains focus.
 */
export function useUnreadCount() {
  const status = useAuthStore((state) => state.status)
  return useQuery({
    queryKey: queryKeys.notifications.unread,
    queryFn: ({ signal }) => apiRequest<UnreadCount>(`${BASE}/unread-count`, { signal }),
    enabled: status === 'authenticated',
    staleTime: 30_000,
  })
}

export function useMarkNotificationRead() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id }: { id: string }) => apiRequest<AppNotification>(`${BASE}/${id}/read`, { method: 'POST' }),
    onSuccess: () => invalidateNotifications(queryClient),
  })
}

export function useMarkAllNotificationsRead() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => apiRequest<MarkAllRead>(`${BASE}/read-all`, { method: 'POST' }),
    onSuccess: (result) => {
      queryClient.setQueryData<UnreadCount>(queryKeys.notifications.unread, { unread: result.unread })
      return invalidateNotifications(queryClient)
    },
  })
}

export function useNotificationPreferences() {
  return useQuery({
    queryKey: queryKeys.notificationPreferences,
    queryFn: ({ signal }) => apiRequest<NotificationPreferences>('/api/v1/me/notification-preferences', { signal }),
  })
}

/** Saves the changed preferences (the others keep their value); the answer is the full matrix. */
export function useUpdateNotificationPreferences() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: NotificationPreferencesInput) =>
      apiRequest<NotificationPreferences>('/api/v1/me/notification-preferences', { method: 'PUT', body: input }),
    onSuccess: (preferences) => {
      queryClient.setQueryData(queryKeys.notificationPreferences, preferences)
    },
  })
}

type Client = ReturnType<typeof useQueryClient>

export function invalidateNotifications(queryClient: Client) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.notifications.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.dashboard }),
  ])
}

/** Readable names of the notification types (the preferences matrix and the list filters). */
export const NOTIFICATION_TYPE_LABELS: Record<string, string> = {
  '*': 'Everything else',
  'event.cancelled': 'Event cancelled',
  'event.scheduled': 'Event scheduled',
  'resource.shortage_detected': 'Equipment shortage',
  'ai.proposal_ready': 'AI proposal ready',
  'ai.proposal_invalid': 'AI proposal failed the checks',
  'registration.cancelled': 'Registration cancelled',
  'registration.promoted': 'Waitlist place became a seat',
  'reservation.held': 'Venue hold to confirm',
  'reservation.confirmed': 'Venue confirmed',
  'reservation.released': 'Venue released',
  'reservation.expired': 'Venue hold expired',
  'reservation.cancelled': 'Venue booking cancelled',
  'allocation.held': 'Equipment hold to confirm',
  'allocation.confirmed': 'Equipment confirmed',
  'allocation.released': 'Equipment released',
  'allocation.expired': 'Equipment hold expired',
  'approval.requested': 'Approval requested',
  'approval.decided': 'Approval decided',
  'approval.reminder': 'Approval reminder',
}

export function notificationTypeLabel(type: string): string {
  return NOTIFICATION_TYPE_LABELS[type] ?? type
}

/** Only app-relative links are followed (a stored link never sends the user to another site). */
export function safeNotificationLink(link: string | null | undefined): string | null {
  // One leading slash only: '//host' and '/\\host' are protocol-relative URLs to another site in browsers.
  return link && /^\/(?![/\\])/.test(link) ? link : null
}
