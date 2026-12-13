import { Bell, CheckCheck } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'
import {
  safeNotificationLink,
  useMarkAllNotificationsRead,
  useMarkNotificationRead,
  useNotifications,
  useUnreadCount,
} from '@/features/notifications/api'
import { relativeTime } from '@/lib/dates'
import { cn } from '@/lib/utils'

export const NOTIFICATIONS_PAGE = '/app/notifications'

/** The bell: the live unread count, and the latest notifications when opened. Never shows a made-up count. */
export function NotificationsBell() {
  const [open, setOpen] = useState(false)
  const navigate = useNavigate()
  const unread = useUnreadCount()
  const count = unread.data?.unread ?? 0
  const label = count > 0 ? `Notifications, ${String(count)} unread` : 'Notifications'

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={label} title={label} className="relative">
          <Bell aria-hidden="true" />
          {count > 0 ? (
            <span
              data-testid="unread-badge"
              aria-hidden="true"
              className="absolute top-1 right-1 flex min-w-4 items-center justify-center rounded-full bg-primary px-1 text-[10px] leading-4 font-semibold text-primary-foreground"
            >
              {count > 99 ? '99+' : count}
            </span>
          ) : null}
        </Button>
      </PopoverTrigger>
      <PopoverContent align="end" className="w-80 p-0 text-sm">
        {open ? (
          <BellPanel
            unread={count}
            onOpen={(link) => {
              setOpen(false)
              void navigate(link)
            }}
          />
        ) : null}
      </PopoverContent>
    </Popover>
  )
}

function BellPanel({ unread, onOpen }: { unread: number; onOpen: (link: string) => void }) {
  const latest = useNotifications({ pageSize: 5 })
  const markRead = useMarkNotificationRead()
  const markAll = useMarkAllNotificationsRead()

  return (
    <div className="flex flex-col">
      <div className="flex items-center justify-between gap-2 border-b px-4 py-3">
        <p className="font-medium">Notifications</p>
        <Button
          variant="ghost"
          size="sm"
          disabled={unread === 0 || markAll.isPending}
          onClick={() => {
            markAll.mutate()
          }}
        >
          <CheckCheck aria-hidden="true" />
          Mark all read
        </Button>
      </div>
      {latest.isPending ? (
        <LoadingState label="Loading notifications…" rows={2} />
      ) : latest.isError ? (
        <ErrorState error={latest.error} onRetry={() => void latest.refetch()} className="py-6" />
      ) : latest.data.items.length === 0 ? (
        <p className="px-4 py-6 text-center text-muted-foreground">You have no notifications yet.</p>
      ) : (
        <ul className="max-h-80 divide-y overflow-y-auto">
          {latest.data.items.map((item) => (
            <li key={item.id}>
              <button
                type="button"
                className={cn(
                  'flex w-full flex-col gap-0.5 px-4 py-3 text-left hover:bg-accent focus-visible:bg-accent focus-visible:outline-none',
                  !item.readAt && 'bg-accent/40',
                )}
                onClick={() => {
                  if (!item.readAt) markRead.mutate({ id: item.id })
                  onOpen(safeNotificationLink(item.link) ?? NOTIFICATIONS_PAGE)
                }}
              >
                <span className="flex items-center gap-2 font-medium">
                  {!item.readAt ? (
                    <span className="size-2 shrink-0 rounded-full bg-primary" aria-hidden="true" />
                  ) : null}
                  <span className="line-clamp-1">{item.title}</span>
                  {!item.readAt ? <span className="sr-only">(unread)</span> : null}
                </span>
                <span className="line-clamp-2 text-muted-foreground">{item.body}</span>
                <span className="text-xs text-muted-foreground">{relativeTime(item.createdAt)}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      <div className="border-t p-2">
        <Button asChild variant="ghost" size="sm" className="w-full">
          <Link to={NOTIFICATIONS_PAGE}>View all notifications</Link>
        </Button>
      </div>
    </div>
  )
}
