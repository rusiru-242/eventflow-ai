import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2, RefreshCw } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { FormAlert } from '@/components/form-field'
import { Section } from '@/components/section'
import { ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { applyApiError } from '@/features/auth/form-errors'
import { useEventHistory, useUpdateEvent } from '@/features/events/api'
import { AudienceFields, BasicsFields, WhenFields } from '@/features/organizer/event-fields'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { isStale, STALE_MESSAGE } from '@/features/organizer/feedback'
import { ReadinessChecklist } from '@/features/organizer/readiness-checklist'
import {
  EVENT_FIELDS,
  eventDetailsSchema,
  eventValuesFrom,
  toEventInput,
  type EventDetailsValues,
} from '@/features/organizer/schemas'
import { formatDateTime } from '@/lib/dates'

export function OverviewTab({ event, readiness, onReload }: TabProps) {
  const canEdit = readiness.actions.some((a) => a.action === 'edit' && a.allowed)
  return (
    <div className="grid grid-cols-1 gap-8 xl:grid-cols-[minmax(0,1fr)_380px]">
      <div className="flex flex-col gap-8">
        <Section title="Readiness" description="What this event needs before each next step.">
          <ReadinessChecklist readiness={readiness} timeZone={event.timeZone} />
        </Section>
        <Section
          title="Details"
          description={
            canEdit ? 'Changes are saved to this event only.' : 'The details cannot be changed in this status.'
          }
        >
          {canEdit ? <DetailsForm event={event} onReload={onReload} /> : <DetailsView event={event} />}
        </Section>
      </div>
      <Section title="History">
        <History eventId={event.id} />
      </Section>
    </div>
  )
}

function DetailsView({ event }: { event: TabProps['event'] }) {
  const rows: [string, string][] = [
    ['Expected attendance', String(event.expectedAttendance)],
    ['Visibility', event.visibility],
    ['Time zone', event.timeZone],
    ['Description', event.description ?? '—'],
  ]
  return (
    <dl className="grid gap-3 rounded-xl border bg-card p-5 text-sm sm:grid-cols-[180px_1fr]">
      {rows.map(([term, value]) => (
        <div key={term} className="contents">
          <dt className="font-medium text-muted-foreground">{term}</dt>
          <dd className="break-words whitespace-pre-line">{value}</dd>
        </div>
      ))}
    </dl>
  )
}

function DetailsForm({ event, onReload }: { event: TabProps['event']; onReload: () => void }) {
  const update = useUpdateEvent()
  // The version a save was refused for (412): the notice shows until a newer version is loaded.
  const [staleVersion, setStaleVersion] = useState<string | null>(null)
  const stale = staleVersion === event.version
  const form = useForm<EventDetailsValues>({
    resolver: zodResolver(eventDetailsSchema),
    defaultValues: eventValuesFrom(event),
  })
  const { reset } = form

  // A newer version arrived (after a reload or another save): show it unless the user is mid-edit.
  useEffect(() => {
    if (!form.formState.isDirty) reset(eventValuesFrom(event))
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only when the server version changes
  }, [event.version])

  const onSubmit = form.handleSubmit(async (values) => {
    try {
      const saved = await update.mutateAsync({ id: event.id, version: event.version, input: toEventInput(values) })
      reset(eventValuesFrom(saved))
      toast.success('Details saved.')
    } catch (error) {
      if (isStale(error)) {
        setStaleVersion(event.version)
        return
      }
      applyApiError(error, form.setError, EVENT_FIELDS)
    }
  })

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-6 rounded-xl border bg-card p-5">
      {stale ? (
        <div
          role="alert"
          className="flex flex-col gap-2 rounded-md border border-status-warning-foreground/30 bg-status-warning px-3 py-2 text-sm text-status-warning-foreground sm:flex-row sm:items-center sm:justify-between"
        >
          <span>{STALE_MESSAGE}. Your unsaved changes are kept in the form until you reload.</span>
          <Button
            type="button"
            size="sm"
            variant="outline"
            onClick={() => {
              form.reset(eventValuesFrom(event))
              onReload()
            }}
          >
            <RefreshCw aria-hidden="true" />
            Reload
          </Button>
        </div>
      ) : null}
      <FormAlert message={form.formState.errors.root?.message} />
      <BasicsFields form={form} />
      <WhenFields form={form} />
      <AudienceFields form={form} />
      <div className="flex gap-2">
        <Button type="submit" disabled={form.formState.isSubmitting || !form.formState.isDirty}>
          {form.formState.isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Save details
        </Button>
        <Button
          type="button"
          variant="ghost"
          disabled={!form.formState.isDirty}
          onClick={() => {
            form.reset(eventValuesFrom(event))
          }}
        >
          Discard changes
        </Button>
      </div>
    </form>
  )
}

function History({ eventId }: { eventId: string }) {
  const history = useEventHistory(eventId)
  if (history.isPending) return <LoadingState label="Loading history…" rows={2} />
  if (history.isError) return <ErrorState error={history.error} onRetry={() => void history.refetch()} />
  return (
    <ol className="flex flex-col gap-3 rounded-xl border bg-card p-4">
      {[...history.data].reverse().map((entry) => (
        <li key={`${entry.changedAt}-${entry.toStatus}`} className="flex flex-col gap-1 text-sm">
          <span className="flex flex-wrap items-center gap-2">
            <StatusBadge domain="event" status={entry.toStatus} />
            <time dateTime={entry.changedAt} className="text-xs text-muted-foreground">
              {formatDateTime(entry.changedAt, 'UTC')} UTC
            </time>
          </span>
          {entry.reason ? <span className="text-muted-foreground">{entry.reason}</span> : null}
        </li>
      ))}
    </ol>
  )
}
