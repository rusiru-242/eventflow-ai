import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { useScheduleEvent, useSubmitForApproval } from '@/features/approvals/api'
import { useDeleteEvent, useTransitionEvent } from '@/features/events/api'
import { toastMutationError } from '@/features/organizer/feedback'
import type { EventResponse, Readiness } from '@/lib/api/types'

type ActionKey = 'submit' | 'schedule' | 'publish' | 'complete' | 'cancel' | 'delete'

const CONFIRM: Record<Exclude<ActionKey, 'cancel'>, { label: string; title: string; body: string; done: string }> = {
  submit: {
    label: 'Submit for approval',
    title: 'Submit this event for approval?',
    body: 'Approvers review the venue, resources and budget. Most details are locked while it is under review, and your holds are extended to cover the review.',
    done: 'Submitted for approval.',
  },
  schedule: {
    label: 'Schedule',
    title: 'Schedule this event?',
    body: 'The budget is locked and the venue and equipment stay booked. You can publish it afterwards.',
    done: 'Event scheduled.',
  },
  publish: {
    label: 'Publish',
    title: 'Publish this event?',
    body: 'It appears on the public site (if public) and people can register.',
    done: 'Event published.',
  },
  complete: {
    label: 'Mark completed',
    title: 'Mark this event as completed?',
    body: 'Registrations close. This cannot be undone.',
    done: 'Event completed.',
  },
  delete: {
    label: 'Delete draft',
    title: 'Delete this draft?',
    body: 'The draft and its ticket types are removed. This cannot be undone.',
    done: 'Draft deleted.',
  },
}

const ORDER: ActionKey[] = ['submit', 'schedule', 'publish', 'complete', 'cancel', 'delete']

/**
 * The event's next steps, exactly as the API's readiness reports them: a button is enabled only when its action is
 * allowed, and a disabled button says why (the API still checks again on every call).
 */
export function EventActions({
  event,
  readiness,
  onReload,
}: {
  event: EventResponse
  readiness: Readiness
  onReload: () => void
}) {
  const navigate = useNavigate()
  const submit = useSubmitForApproval()
  const schedule = useScheduleEvent()
  const transition = useTransitionEvent()
  const remove = useDeleteEvent()
  const [cancelOpen, setCancelOpen] = useState(false)
  const [reason, setReason] = useState('')
  const busy = submit.isPending || schedule.isPending || transition.isPending || remove.isPending

  const run = async (key: ActionKey) => {
    try {
      switch (key) {
        case 'submit':
          await submit.mutateAsync({ eventId: event.id })
          break
        case 'schedule':
          await schedule.mutateAsync({ eventId: event.id })
          break
        case 'publish':
          await transition.mutateAsync({ id: event.id, to: 'Published', version: event.version })
          break
        case 'complete':
          await transition.mutateAsync({ id: event.id, to: 'Completed', version: event.version })
          break
        case 'cancel':
          await transition.mutateAsync({
            id: event.id,
            to: 'Cancelled',
            version: event.version,
            ...(reason.trim() ? { reason: reason.trim() } : {}),
          })
          setCancelOpen(false)
          toast.success('Event cancelled. Registered attendees are notified.')
          return
        case 'delete':
          await remove.mutateAsync({ id: event.id, version: event.version })
          toast.success(CONFIRM.delete.done)
          void navigate('/organizer/events')
          return
      }
      toast.success(CONFIRM[key].done)
    } catch (error) {
      toastMutationError(error, onReload)
    }
  }

  const actions = ORDER.flatMap((key) => {
    const action = readiness.actions.find((a) => a.action === key)
    return action ? [{ key, ...action }] : []
  })
  if (actions.length === 0) return null

  return (
    <div className="flex flex-col items-start gap-2 sm:items-end">
      <div className="flex flex-wrap gap-2">
        {actions.map(({ key, allowed, reasons }) => {
          const reasonId = `action-${key}-reasons`
          const button = (
            <Button
              variant={key === 'cancel' || key === 'delete' ? 'outline' : 'default'}
              disabled={!allowed || busy}
              {...(!allowed && reasons.length > 0 ? { 'aria-describedby': reasonId } : {})}
              onClick={
                key === 'cancel'
                  ? () => {
                      setCancelOpen(true)
                    }
                  : undefined
              }
            >
              {busy ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              {key === 'cancel' ? 'Cancel event' : CONFIRM[key].label}
            </Button>
          )
          return (
            <div key={key}>
              {key === 'cancel' || !allowed ? (
                button
              ) : (
                <ConfirmDialog
                  trigger={button}
                  title={CONFIRM[key].title}
                  description={CONFIRM[key].body}
                  confirmLabel={CONFIRM[key].label}
                  destructive={key === 'delete'}
                  onConfirm={() => void run(key)}
                />
              )}
              {!allowed && reasons.length > 0 ? (
                <span id={reasonId} className="sr-only">
                  {reasons.join(' ')}
                </span>
              ) : null}
            </div>
          )
        })}
      </div>
      {actions.some((a) => !a.allowed && a.key !== 'delete' && a.key !== 'cancel') ? (
        <p className="text-xs text-muted-foreground">The checklist on the Overview tab shows what is missing.</p>
      ) : null}

      <Dialog open={cancelOpen} onOpenChange={setCancelOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Cancel this event?</DialogTitle>
            <DialogDescription>
              Registrations are cancelled and attendees are notified. Venue and equipment bookings are released. This
              cannot be undone.
            </DialogDescription>
          </DialogHeader>
          <div className="flex flex-col gap-2">
            <Label htmlFor="cancel-reason">Reason (shown to attendees)</Label>
            <Textarea
              id="cancel-reason"
              maxLength={1000}
              value={reason}
              onChange={(e) => {
                setReason(e.target.value)
              }}
            />
          </div>
          <DialogFooter>
            <Button
              variant="outline"
              onClick={() => {
                setCancelOpen(false)
              }}
            >
              Keep event
            </Button>
            <Button variant="destructive" disabled={busy} onClick={() => void run('cancel')}>
              {busy ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Cancel event
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}
