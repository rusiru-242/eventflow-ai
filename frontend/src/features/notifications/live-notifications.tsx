import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { createNotificationsConnection, startWithRetry } from '@/features/notifications/live'
import { safeNotificationLink } from '@/features/notifications/api'
import { useAuthStore } from '@/stores/auth-store'

/**
 * Keeps one live notifications connection while the user is signed in (mounted once by the portal layout).
 * Signing out stops it; a new sign-in starts a new one with the new user's token.
 */
export function LiveNotifications() {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const signedIn = useAuthStore((state) => state.status === 'authenticated')

  useEffect(() => {
    if (!signedIn) return
    let stopped = false
    const connection = createNotificationsConnection(queryClient, {
      onNotification: (notification) => {
        const link = safeNotificationLink(notification.link)
        toast(notification.title, {
          description: notification.body,
          ...(link ? { action: { label: 'Open', onClick: () => void navigate(link) } } : {}),
        })
      },
    })
    startWithRetry(connection, () => stopped)
    return () => {
      stopped = true
      void connection.stop()
    }
  }, [signedIn, queryClient, navigate])

  return null
}
