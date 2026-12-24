import { Bell, CheckCheck } from 'lucide-react'
import { useState } from 'react'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { NotificationItem } from '@/features/attendee/notification-item'
import { useMarkAllNotificationsRead, useNotifications, useUnreadCount } from '@/features/notifications/api'
import { usePageMeta } from '@/lib/seo'

const PAGE_SIZE = 20

/** /app/notifications: every notification, all or unread only, with mark read and mark all read. */
export function NotificationsPage() {
  usePageMeta({ title: 'Notifications' })
  const [filter, setFilter] = useState<'all' | 'unread'>('all')
  const [page, setPage] = useState(1)
  const list = useNotifications({ page, pageSize: PAGE_SIZE, ...(filter === 'unread' ? { unread: true } : {}) })
  const unread = useUnreadCount()
  const markAll = useMarkAllNotificationsRead()
  const unreadCount = unread.data?.unread ?? 0

  return (
    <>
      <PageHeader
        label="Inbox"
        title="Notifications"
        description="Updates about your registrations, tickets and events. They arrive live while you are signed in."
        actions={
          <Button
            variant="outline"
            disabled={unreadCount === 0 || markAll.isPending}
            onClick={() => {
              markAll.mutate()
            }}
          >
            <CheckCheck aria-hidden="true" />
            Mark all read
          </Button>
        }
      />
      <Tabs
        value={filter}
        onValueChange={(value) => {
          setFilter(value === 'unread' ? 'unread' : 'all')
          setPage(1)
        }}
      >
        <TabsList aria-label="Show">
          <TabsTrigger value="all">All</TabsTrigger>
          <TabsTrigger value="unread">Unread{unreadCount > 0 ? ` (${String(unreadCount)})` : ''}</TabsTrigger>
        </TabsList>
        {/* The list is the tab panel: each trigger's aria-controls must point at a real element. */}
        <TabsContent value={filter} className="mt-4 flex flex-col gap-4">
          {list.isPending ? (
            <LoadingState label="Loading notifications…" rows={4} />
          ) : list.isError ? (
            <ErrorState error={list.error} onRetry={() => void list.refetch()} retrying={list.isFetching} />
          ) : list.data.items.length === 0 ? (
            <EmptyState
              icon={Bell}
              title={filter === 'unread' ? 'You are all caught up' : 'No notifications yet'}
              description={
                filter === 'unread'
                  ? 'Nothing unread.'
                  : 'We tell you here when a registration changes, a waitlist place becomes a seat or an event is cancelled.'
              }
              className="rounded-xl border border-dashed"
            />
          ) : (
            <>
              <ul className="flex flex-col divide-y rounded-xl border bg-card">
                {list.data.items.map((notification) => (
                  <li key={notification.id}>
                    <NotificationItem notification={notification} />
                  </li>
                ))}
              </ul>
              <Pager
                page={list.data.page}
                totalPages={list.data.totalPages}
                totalCount={list.data.totalCount}
                onPageChange={setPage}
                label="Notification pages"
              />
            </>
          )}
        </TabsContent>
      </Tabs>
    </>
  )
}
