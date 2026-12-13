import { Check } from 'lucide-react'
import { Link } from 'react-router-dom'
import { Button } from '@/components/ui/button'
import { notificationTypeLabel, safeNotificationLink, useMarkNotificationRead } from '@/features/notifications/api'
import type { AppNotification } from '@/lib/api/types'
import { relativeTime } from '@/lib/dates'
import { cn } from '@/lib/utils'

/** One notification: unread marker, title, body, when, its link and "Mark read". */
export function NotificationItem({
  notification,
  compact = false,
}: {
  notification: AppNotification
  compact?: boolean
}) {
  const markRead = useMarkNotificationRead()
  const link = safeNotificationLink(notification.link)
  const unread = !notification.readAt
  return (
    <article
      aria-label={`${notification.title}${unread ? ' (unread)' : ''}`}
      className={cn('flex gap-3 p-4', unread && 'bg-accent/40')}
    >
      <span
        className={cn('mt-1.5 size-2 shrink-0 rounded-full', unread ? 'bg-primary' : 'bg-transparent')}
        aria-hidden="true"
      />
      <div className="flex min-w-0 flex-1 flex-col gap-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-3">
          <h3 className="font-medium">{notification.title}</h3>
          <time dateTime={notification.createdAt} className="text-xs text-muted-foreground">
            {relativeTime(notification.createdAt)}
          </time>
        </div>
        <p className={cn('text-sm text-muted-foreground', compact && 'line-clamp-2')}>{notification.body}</p>
        {!compact ? <p className="text-xs text-muted-foreground">{notificationTypeLabel(notification.type)}</p> : null}
        {(link ?? unread) ? (
          <div className="mt-1 flex flex-wrap gap-2">
            {link ? (
              <Button
                asChild
                size="sm"
                variant="outline"
                onClick={() => {
                  if (unread) markRead.mutate({ id: notification.id })
                }}
              >
                <Link to={link}>Open</Link>
              </Button>
            ) : null}
            {unread && !compact ? (
              <Button
                size="sm"
                variant="ghost"
                disabled={markRead.isPending}
                onClick={() => {
                  markRead.mutate({ id: notification.id })
                }}
              >
                <Check aria-hidden="true" />
                Mark read
              </Button>
            ) : null}
          </div>
        ) : null}
      </div>
    </article>
  )
}
