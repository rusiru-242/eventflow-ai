import {
  HttpTransportType,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type HubConnection,
  type IRetryPolicy,
  type RetryContext,
} from '@microsoft/signalr'
import type { QueryClient } from '@tanstack/react-query'
import { refreshAccessToken } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { AppNotification, UnreadCount } from '@/lib/api/types'
import { env } from '@/lib/env'
import { useAuthStore } from '@/stores/auth-store'

export const HUB_PATH = '/hubs/notifications'

/** Reconnect delays: 0, 2, 5, 10, 20, 30 s, then every 30 s with up to 20 % jitter. Never gives up. */
export const reconnectPolicy: IRetryPolicy = {
  nextRetryDelayInMilliseconds({ previousRetryCount }: RetryContext): number {
    const steps = [0, 2_000, 5_000, 10_000, 20_000, 30_000]
    const base = steps[Math.min(previousRetryCount, steps.length - 1)] ?? 30_000
    return base === 0 ? 0 : Math.round(base * (1 + Math.random() * 0.2))
  },
}

/** A token for the hub: refreshed first when it is missing or about to expire (the hub checks it on connect). */
export async function hubAccessToken(): Promise<string> {
  const { accessToken, accessTokenExpiresAt } = useAuthStore.getState()
  const expiresSoon = accessTokenExpiresAt !== null && Date.parse(accessTokenExpiresAt) - Date.now() < 30_000
  if (!accessToken || expiresSoon) {
    await refreshAccessToken().catch(() => false)
  }
  return useAuthStore.getState().accessToken ?? ''
}

export interface LiveHandlers {
  onNotification?: (notification: AppNotification) => void
}

/**
 * Builds the live notifications connection. Server → client only:
 * - `notificationCreated`: refetch the lists and the dashboard, and the attendance pages (a promotion or a
 *   cancellation changed them);
 * - `unreadCountChanged`: set the bell's count without a request.
 */
export function createNotificationsConnection(queryClient: QueryClient, handlers: LiveHandlers = {}): HubConnection {
  const connection = new HubConnectionBuilder()
    .withUrl(`${env.apiBaseUrl}${HUB_PATH}`, {
      accessTokenFactory: hubAccessToken,
      transport: HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents,
    })
    .withAutomaticReconnect(reconnectPolicy)
    .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.None)
    .build()

  connection.on('notificationCreated', (notification: AppNotification) => {
    void queryClient.invalidateQueries({ queryKey: queryKeys.notifications.all })
    void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard })
    void queryClient.invalidateQueries({ queryKey: queryKeys.me.all })
    handlers.onNotification?.(notification)
  })
  connection.on('unreadCountChanged', (count: UnreadCount) => {
    queryClient.setQueryData<UnreadCount>(queryKeys.notifications.unread, { unread: count.unread })
  })
  // After a reconnect, anything pushed while offline is fetched again.
  connection.onreconnected(() => {
    void queryClient.invalidateQueries({ queryKey: queryKeys.notifications.all })
  })
  return connection
}

/** Starts the connection, retrying the first start with the same backoff until stopped. */
export function startWithRetry(connection: HubConnection, isStopped: () => boolean): void {
  let attempt = 0
  const tryStart = () => {
    if (isStopped() || connection.state !== HubConnectionState.Disconnected) return
    connection.start().catch(() => {
      const delay = reconnectPolicy.nextRetryDelayInMilliseconds({
        previousRetryCount: ++attempt,
        elapsedMilliseconds: 0,
        retryReason: new Error('start failed'),
      })
      if (!isStopped()) setTimeout(tryStart, delay ?? 30_000)
    })
  }
  tryStart()
}
