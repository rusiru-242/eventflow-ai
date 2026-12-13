import { zodResolver } from '@hookform/resolvers/zod'
import { Bot, Loader2, Plus, Sparkles, Trash2 } from 'lucide-react'
import { useFieldArray, useForm } from 'react-hook-form'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { phaseLabel } from '@/app/phases'
import { FormAlert, FormField, TextareaField } from '@/components/form-field'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { applyApiError } from '@/features/auth/form-errors'
import { usePlanningRequests, useSavePlanningRequest } from '@/features/organizer/api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { planningSchema, toPlanningInput, type PlanningValues } from '@/features/organizer/schemas'
import { selectClass } from '@/features/organizer/ui'
import type { EventRequest } from '@/lib/api/types'
import { formatDateTime, utcToZonedLocal } from '@/lib/dates'
import { cn } from '@/lib/utils'

/** The statuses in which the API accepts a planning request (PlanningRequestService). */
const PLANNABLE = new Set(['Draft', 'ChangesRequested', 'PlanningFailed'])
const FORMATS = [
  ['InPerson', 'In person'],
  ['Hybrid', 'Hybrid'],
  ['Online', 'Online'],
] as const

/** Says plainly that no agent runs yet (CLAUDE.md rule 7: nothing pretends to work). */
function NotEnabledNotice() {
  return (
    <div
      role="note"
      className="flex gap-3 rounded-xl border border-status-ai-foreground/20 bg-status-ai p-4 text-sm text-status-ai-foreground"
    >
      <Sparkles className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
      <div className="flex flex-col gap-1">
        <p className="font-medium">AI planning is not enabled yet</p>
        <p>
          Your planning request is saved with the event, but no agent runs until {phaseLabel(13)}. Nothing is booked or
          changed for you: when the agents arrive they only propose, and you approve before anything happens.
        </p>
      </div>
    </div>
  )
}

function defaults(event: TabProps['event'], latest: EventRequest | undefined): PlanningValues {
  const r = latest?.requirements
  const window =
    r?.preferredWindow ?? (event.startsAt && event.endsAt ? { from: event.startsAt, to: event.endsAt } : null)
  return {
    objectives: latest?.objectives ?? '',
    expectedAttendance: r?.expectedAttendance ?? Math.max(1, event.expectedAttendance),
    format: r?.format ?? 'InPerson',
    fromLocal: window ? utcToZonedLocal(window.from, event.timeZone) : '',
    toLocal: window ? utcToZonedLocal(window.to, event.timeZone) : '',
    durationHours: r?.durationHours != null ? String(r.durationHours) : '',
    features: (r?.requiredVenueFeatures ?? []).join(', '),
    equipment: (r?.equipmentWishes ?? []).map((w) => ({ name: w.categoryOrItem, quantity: w.quantity })),
    budgetLimit: r?.budgetLimit ?? '',
    notes: r?.notes ?? '',
  }
}

export function PlanningTab({ event }: TabProps) {
  const requests = usePlanningRequests(event.id)
  const plannable = PLANNABLE.has(event.status)

  return (
    <div className="flex flex-col gap-8">
      <NotEnabledNotice />
      {requests.isPending ? (
        <LoadingState label="Loading planning requests…" />
      ) : requests.isError ? (
        <ErrorState error={requests.error} onRetry={() => void requests.refetch()} />
      ) : (
        <div className="grid grid-cols-1 gap-8 xl:grid-cols-[minmax(0,1fr)_340px]">
          <Section
            title="Planning request"
            description={
              plannable
                ? 'Describe what you need. Each save keeps a new version.'
                : 'Planning requests can be saved while the event is a draft or has changes requested.'
            }
          >
            {plannable ? (
              <PlanningForm event={event} latest={requests.data[0]} key={requests.data[0]?.id ?? 'new'} />
            ) : (
              <EmptyState
                icon={Bot}
                title="Planning is closed for this event"
                className="rounded-xl border border-dashed"
              />
            )}
          </Section>
          <Section title="Saved versions">
            {requests.data.length === 0 ? (
              <p className="text-sm text-muted-foreground">No request saved yet.</p>
            ) : (
              <ol className="flex flex-col divide-y rounded-xl border bg-card">
                {requests.data.map((request) => (
                  <li key={request.id} className="flex flex-col gap-1 p-4 text-sm">
                    <span className="font-medium">Version {request.version}</span>
                    <span className="text-xs text-muted-foreground">
                      {formatDateTime(request.submittedAt, event.timeZone)} · {request.requirements.expectedAttendance}{' '}
                      people
                    </span>
                    <span className="line-clamp-2 text-muted-foreground">{request.objectives}</span>
                  </li>
                ))}
              </ol>
            )}
            <Button asChild variant="outline" size="sm" className="self-start">
              <Link to={`/organizer/events/${event.id}/proposal`}>View AI proposal</Link>
            </Button>
          </Section>
        </div>
      )}
    </div>
  )
}

function PlanningForm({ event, latest }: { event: TabProps['event']; latest: EventRequest | undefined }) {
  const save = useSavePlanningRequest()
  const form = useForm<PlanningValues>({
    resolver: zodResolver(planningSchema),
    defaultValues: defaults(event, latest),
  })
  const { register, formState, control } = form
  const equipment = useFieldArray({ control, name: 'equipment' })

  const onSubmit = form.handleSubmit(async (values) => {
    try {
      const result = await save.mutateAsync({ eventId: event.id, input: toPlanningInput(values, event.timeZone) })
      toast.success(`Planning request saved (version ${String(result.eventRequest.version)}).`, {
        description:
          result.aiStatus === 'not-enabled' ? 'AI planning is not enabled yet, so no agent runs.' : undefined,
      })
    } catch (error) {
      applyApiError(error, form.setError, [])
    }
  })

  const e = formState.errors
  return (
    <form noValidate onSubmit={(ev) => void onSubmit(ev)} className="flex flex-col gap-5 rounded-xl border bg-card p-5">
      <FormAlert message={e.root?.message} />
      <TextareaField
        id="plan-objectives"
        label="Objectives"
        rows={4}
        description="What should the event achieve, and for whom?"
        error={e.objectives?.message}
        {...register('objectives')}
      />
      <div className="grid gap-4 sm:grid-cols-2">
        <FormField
          id="plan-attendance"
          type="number"
          min={1}
          label="Expected attendance"
          error={e.expectedAttendance?.message}
          {...register('expectedAttendance', { valueAsNumber: true })}
        />
        <div className="flex flex-col gap-2">
          <Label htmlFor="plan-format">Format</Label>
          <select id="plan-format" className={cn(selectClass, 'w-full')} {...register('format')}>
            {FORMATS.map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </select>
        </div>
        <FormField
          id="plan-from"
          type="datetime-local"
          label="Preferred window from"
          description={`Local time in ${event.timeZone}.`}
          error={e.fromLocal?.message}
          {...register('fromLocal')}
        />
        <FormField
          id="plan-to"
          type="datetime-local"
          label="Preferred window to"
          error={e.toLocal?.message}
          {...register('toLocal')}
        />
        <FormField
          id="plan-duration"
          inputMode="decimal"
          label="Duration (hours)"
          error={e.durationHours?.message}
          {...register('durationHours')}
        />
        <FormField
          id="plan-budget"
          inputMode="decimal"
          label="Budget limit"
          description="In the platform currency. Leave empty for no limit."
          error={e.budgetLimit?.message}
          {...register('budgetLimit')}
        />
      </div>
      <FormField
        id="plan-features"
        label="Required venue features"
        description="Comma-separated, for example: projector, wheelchair access."
        error={e.features?.message}
        {...register('features')}
      />
      <fieldset className="flex flex-col gap-3">
        <legend className="mb-1 text-sm font-medium">Equipment wishes</legend>
        {equipment.fields.length === 0 ? <p className="text-sm text-muted-foreground">None.</p> : null}
        {equipment.fields.map((field, index) => (
          <div key={field.id} className="flex items-start gap-2">
            <div className="flex flex-1 flex-col gap-1">
              <Input
                aria-label={`Item ${String(index + 1)}`}
                placeholder="Item or category"
                // eslint-disable-next-line @typescript-eslint/restrict-template-expressions -- RHF field paths are typed `equipment.${number}`
                {...register(`equipment.${index}.name`)}
                {...(e.equipment?.[index]?.name ? { 'aria-invalid': true } : {})}
              />
              {e.equipment?.[index]?.name ? (
                <p className="text-sm text-destructive">{e.equipment[index].name.message}</p>
              ) : null}
            </div>
            <Input
              type="number"
              min={1}
              className="w-24"
              aria-label={`Quantity of item ${String(index + 1)}`}
              // eslint-disable-next-line @typescript-eslint/restrict-template-expressions -- RHF field paths are typed `equipment.${number}`
              {...register(`equipment.${index}.quantity`, { valueAsNumber: true })}
            />
            <Button
              type="button"
              variant="ghost"
              size="icon"
              aria-label={`Remove item ${String(index + 1)}`}
              onClick={() => {
                equipment.remove(index)
              }}
            >
              <Trash2 aria-hidden="true" />
            </Button>
          </div>
        ))}
        <Button
          type="button"
          variant="outline"
          size="sm"
          className="self-start"
          disabled={equipment.fields.length >= 50}
          onClick={() => {
            equipment.append({ name: '', quantity: 1 })
          }}
        >
          <Plus aria-hidden="true" />
          Add item
        </Button>
      </fieldset>
      <TextareaField id="plan-notes" label="Notes" rows={3} error={e.notes?.message} {...register('notes')} />
      <Button type="submit" className="self-start" disabled={formState.isSubmitting}>
        {formState.isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
        Save planning request
      </Button>
    </form>
  )
}

/** /organizer/events/:id/proposal: there is no proposal until the agents run (Phase 13–17); say so. */
export function ProposalTab({ event }: TabProps) {
  return (
    <div className="flex flex-col gap-6">
      <NotEnabledNotice />
      <EmptyState
        icon={Bot}
        title="No AI proposal for this event"
        description={
          <>
            When AI planning is enabled, the agents' proposal appears here: ranked venue options, a resource plan, a
            cost estimate, risks and the approvals it needs. You review it, and only your approval lets the backend
            carry it out with the same checks as the manual steps.
          </>
        }
        action={
          <div className="flex flex-wrap justify-center gap-2">
            <Button asChild variant="outline" size="sm">
              <Link to={`/organizer/events/${event.id}/planning`}>Back to AI planning</Link>
            </Button>
            <Button asChild size="sm">
              <Link to={`/organizer/events/${event.id}/venues`}>Plan it manually</Link>
            </Button>
          </div>
        }
        className="rounded-xl border border-dashed"
      />
    </div>
  )
}
