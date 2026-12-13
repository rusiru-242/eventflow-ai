import { useState } from 'react'
import { PageHeader } from '@/components/page-header'
import { Pager } from '@/components/pager'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { useContactMessages, useHandleContactMessage } from '@/features/admin/api'
import { PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { runMutation } from '@/features/organizer/feedback'
import { relativeTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /admin/contact-messages: messages sent through the public contact form. */
export function ContactMessagesPage() {
  usePageMeta({ title: 'Contact messages' })
  const [handled, setHandled] = useState('false')
  const [page, setPage] = useState(1)
  const messages = useContactMessages({
    page,
    pageSize: PAGE_SIZE,
    ...(handled ? { handled: handled === 'true' } : {}),
  })
  const handle = useHandleContactMessage()

  return (
    <>
      <PageHeader title="Contact messages" description="From the public contact form." />
      <SelectField
        label="Show"
        className="max-w-48"
        value={handled}
        onChange={(e) => {
          setHandled(e.target.value)
          setPage(1)
        }}
      >
        <option value="false">Open</option>
        <option value="true">Handled</option>
        <option value="">All</option>
      </SelectField>
      {messages.isPending ? (
        <LoadingState label="Loading messages…" />
      ) : messages.isError ? (
        <ErrorState error={messages.error} onRetry={() => void messages.refetch()} />
      ) : messages.data.items.length === 0 ? (
        <EmptyState title="No messages" />
      ) : (
        <ul className="flex flex-col gap-3">
          {messages.data.items.map((message) => (
            <li key={message.id} className="flex flex-col gap-2 rounded-xl border bg-card p-4">
              <div className="flex flex-col gap-1 sm:flex-row sm:justify-between">
                <h2 className="font-medium break-words">{message.subject}</h2>
                <time className="text-sm text-muted-foreground" dateTime={message.createdAt}>
                  {relativeTime(message.createdAt)}
                </time>
              </div>
              <p className="text-sm break-words text-muted-foreground">
                {message.name} ·{' '}
                <a className="underline" href={`mailto:${message.email}`}>
                  {message.email}
                </a>
              </p>
              <p className="text-sm break-words whitespace-pre-line">{message.message}</p>
              {message.handledAt ? (
                <p className="text-xs text-muted-foreground">
                  Handled by {message.handledByName ?? 'staff'} {relativeTime(message.handledAt)}
                </p>
              ) : (
                <div>
                  <Button
                    size="sm"
                    variant="outline"
                    disabled={handle.isPending}
                    onClick={() => void runMutation(handle.mutateAsync({ id: message.id }), 'Marked as handled')}
                  >
                    Mark handled
                  </Button>
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
      {messages.data ? (
        <Pager
          page={page}
          totalPages={messages.data.totalPages}
          totalCount={messages.data.totalCount}
          onPageChange={setPage}
        />
      ) : null}
    </>
  )
}
