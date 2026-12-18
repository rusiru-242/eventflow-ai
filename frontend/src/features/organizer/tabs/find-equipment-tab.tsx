import { AlertTriangle, CalendarX, Loader2, PackageSearch, Sparkles } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  isResourceAiBusy,
  parseNeeds,
  useQueueResourceRun,
  useRequestAllocations,
  useResourceProposal,
  type AllocationVariables,
  type ResourceFilters,
  type ResourceSource,
} from '@/features/ai/resource-api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import { ApiError } from '@/lib/api-client'
import type { ResourceAllocationResponse, ResourceItem, ResourceLine, ResourceProposal } from '@/lib/api/types'
import { formatDateTime, formatMoney } from '@/lib/dates'

const RESERVABLE = new Set(['Draft', 'ChangesRequested', 'PlanningFailed', 'ProposalReady'])

export const RULE_BASED_LABEL = 'Rule-based'
export const AI_ASSISTED_LABEL = 'AI-assisted — review before acting'

/** Dismissed lines are remembered in this browser only; the server keeps no such list and nothing is changed there. */
const storageKey = (eventId: string) => `eventflow.dismissed-equipment.${eventId}`

function readDismissed(eventId: string): string[] {
  try {
    const parsed: unknown = JSON.parse(localStorage.getItem(storageKey(eventId)) ?? '[]')
    return Array.isArray(parsed) ? parsed.filter((id): id is string => typeof id === 'string') : []
  } catch {
    return []
  }
}

interface Draft {
  attendees: string
  needs: string
  setup: string
  teardown: string
}

function positive(text: string): number | undefined {
  const value = Number.parseInt(text, 10)
  return Number.isFinite(value) && value > 0 ? value : undefined
}

function toFilters(draft: Draft): ResourceFilters {
  const attendees = positive(draft.attendees)
  const setup = positive(draft.setup)
  const teardown = positive(draft.teardown)
  return {
    ...(attendees ? { attendees } : {}),
    ...(setup ? { setupMinutes: setup } : {}),
    ...(teardown ? { teardownMinutes: teardown } : {}),
    needs: parseNeeds(draft.needs),
  }
}

/** The reason an AI run did not produce a list, in the words the organizer needs. */
function aiNotice(list: ResourceProposal): { tone: 'info' | 'warning'; text: string } | null {
  const { state, message } = list.ai
  switch (state) {
    case 'queued':
    case 'running':
      return {
        tone: 'info',
        text: 'The equipment agent is working on the list. This list stays as it is until it finishes.',
      }
    case 'not_enabled':
      return { tone: 'info', text: 'The AI service is not connected, so this is the rule-based list.' }
    case 'rejected':
      return {
        tone: 'warning',
        text: `The AI suggestion was rejected by validation, so this is the rule-based list.${message ? ` ${message}` : ''}`,
      }
    case 'failed':
      return {
        tone: 'warning',
        text: `The AI run did not finish${message ? `: ${message}` : ''}. This is the rule-based list.`,
      }
    default:
      return null
  }
}

export function FindEquipmentTab({ event }: TabProps) {
  const hasDates = Boolean(event.startsAt && event.endsAt)
  const reservable = RESERVABLE.has(event.status)

  const [draft, setDraft] = useState<Draft>({ attendees: '', needs: '', setup: '', teardown: '' })
  const [filters, setFilters] = useState<ResourceFilters>({ needs: [] })
  const [source, setSource] = useState<ResourceSource>('latest')
  const list = useResourceProposal(event.id, filters, source, hasDates)
  const queue = useQueueResourceRun(event.id)
  const [dismissed, setDismissed] = useState(() => readDismissed(event.id))

  const apply = (next: ResourceSource) => {
    setFilters(toFilters(draft))
    setSource(next)
  }
  const dismiss = (needKey: string) => {
    const next = [...new Set([...dismissed, needKey])]
    setDismissed(next)
    localStorage.setItem(storageKey(event.id), JSON.stringify(next))
  }
  const restore = () => {
    setDismissed([])
    localStorage.removeItem(storageKey(event.id))
  }
  const improve = async () => {
    apply('latest')
    try {
      await queue.mutateAsync(toFilters(draft))
    } catch {
      // shown below, from queue.error
    }
  }

  if (!hasDates) {
    return (
      <EmptyState
        icon={CalendarX}
        title="Add dates first"
        description="Equipment is checked for the event's start and end time."
        action={
          <Button asChild variant="outline" size="sm">
            <Link to={`/organizer/events/${event.id}`}>Edit details</Link>
          </Button>
        }
        className="rounded-xl border border-dashed"
      />
    )
  }

  const busy = isResourceAiBusy(list.data?.ai.state)

  return (
    <div className="flex flex-col gap-8">
      <Section
        title="Find equipment"
        description="The list comes from your plan and the needs you add. Building it never holds anything; a hold is always your decision."
      >
        <form
          className="grid gap-4 rounded-xl border bg-card p-5 sm:grid-cols-2 lg:grid-cols-3"
          onSubmit={(e) => {
            e.preventDefault()
            apply('rules')
          }}
        >
          <div className="flex flex-col gap-2 sm:col-span-2 lg:col-span-3">
            <Label htmlFor="fe-needs">Extra needs</Label>
            <Input
              id="fe-needs"
              placeholder="chairs: 100, microphones: 4, projector"
              value={draft.needs}
              onChange={(e) => {
                setDraft({ ...draft, needs: e.target.value })
              }}
            />
            <p className="text-xs text-muted-foreground">
              Separate needs with commas; add a quantity after a colon. Needs from your accepted plan are included.
            </p>
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fe-attendees">Attendees</Label>
            <Input
              id="fe-attendees"
              inputMode="numeric"
              placeholder={String(event.expectedAttendance)}
              value={draft.attendees}
              onChange={(e) => {
                setDraft({ ...draft, attendees: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fe-setup">Setup time before (minutes)</Label>
            <Input
              id="fe-setup"
              inputMode="numeric"
              placeholder="0"
              value={draft.setup}
              onChange={(e) => {
                setDraft({ ...draft, setup: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fe-teardown">Teardown time after (minutes)</Label>
            <Input
              id="fe-teardown"
              inputMode="numeric"
              placeholder="0"
              value={draft.teardown}
              onChange={(e) => {
                setDraft({ ...draft, teardown: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-wrap items-end gap-2">
            <Button type="submit" disabled={list.isFetching && source === 'rules'}>
              Build list
            </Button>
            <Button type="button" variant="outline" disabled={busy || queue.isPending} onClick={() => void improve()}>
              {busy || queue.isPending ? (
                <Loader2 className="animate-spin" aria-hidden="true" />
              ) : (
                <Sparkles aria-hidden="true" />
              )}
              Improve with AI
            </Button>
          </div>
        </form>
        {queue.error ? <QueueError error={queue.error} /> : null}
      </Section>

      {list.isPending ? (
        <LoadingState label="Building the equipment list…" />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <Results
          event={event}
          list={list.data}
          dismissed={dismissed}
          canRequest={reservable}
          setupMinutes={filters.setupMinutes ?? 0}
          teardownMinutes={filters.teardownMinutes ?? 0}
          eventId={event.id}
          onDismiss={dismiss}
          onRestore={restore}
        />
      )}
    </div>
  )
}

function QueueError({ error }: { error: unknown }) {
  let text = 'The AI run could not be started. The rule-based list is still available.'
  if (error instanceof ApiError) {
    if (error.is('no-candidates'))
      text = 'There is nothing for the AI to choose from: add a need, or no catalog item matches.'
    else if (error.status === 409)
      text = 'Another equipment run is still active for this event. Try again when it finishes.'
    else if (error.status === 501) text = 'The AI service is not connected. The rule-based list is still available.'
    else if (error.status === 429 || /quota/i.test(error.message)) text = 'AI quota reached, try later.'
  }
  return (
    <p role="alert" className="text-sm text-destructive">
      {text}
    </p>
  )
}

/** Quantities the organizer edited, by `needKey:equipmentId`. A missing key means "as suggested". */
type Edits = Record<string, string>

const editKey = (needKey: string, equipmentId: string) => `${needKey}:${equipmentId}`

function quantityOf(line: ResourceLine, item: ResourceItem, edits: Edits): number | undefined {
  const text = edits[editKey(line.needKey, item.equipmentId)]
  if (text === undefined) return item.quantity
  const value = Number.parseInt(text, 10)
  return Number.isFinite(value) && value >= 1 && String(value) === text.trim() ? value : undefined
}

function Results({
  event,
  list,
  dismissed,
  canRequest,
  setupMinutes,
  teardownMinutes,
  eventId,
  onDismiss,
  onRestore,
}: {
  event: TabProps['event']
  list: ResourceProposal
  dismissed: readonly string[]
  canRequest: boolean
  setupMinutes: number
  teardownMinutes: number
  eventId: string
  onDismiss: (needKey: string) => void
  onRestore: () => void
}) {
  const request = useRequestAllocations(eventId)
  const [edits, setEdits] = useState<Edits>({})
  const [results, setResults] = useState<Record<string, ResourceAllocationResponse['lines'][number]>>({})
  const notice = aiNotice(list)
  const shown = list.lines.filter((l) => !dismissed.includes(l.needKey))
  const aiAssisted = list.provenance === 'ai_assisted'
  const requestable = shown.filter(
    (l) =>
      l.items.length > 0 &&
      results[l.needKey]?.outcome !== 'held' &&
      l.items.every((i) => quantityOf(l, i, edits) !== undefined),
  )

  const send = async (lines: ResourceLine[]) => {
    const variables: AllocationVariables = {
      lines: lines.map((l) => ({
        needKey: l.needKey,
        items: l.items.map((i) => ({ equipmentId: i.equipmentId, quantity: quantityOf(l, i, edits) ?? i.quantity })),
      })),
      setupMinutes,
      teardownMinutes,
    }
    try {
      const response = await request.mutateAsync(variables)
      setResults((previous) => ({ ...previous, ...Object.fromEntries(response.lines.map((l) => [l.needKey, l])) }))
    } catch (error) {
      toastMutationError(error)
    }
  }

  return (
    <Section
      title="Equipment list"
      description={`For ${formatDateTime(list.window.from, event.timeZone)} to ${formatDateTime(list.window.to, event.timeZone)}, ${String(list.attendees)} guests.`}
    >
      <div className="flex flex-wrap items-center gap-2">
        <Badge variant={aiAssisted ? 'secondary' : 'outline'}>
          {aiAssisted ? AI_ASSISTED_LABEL : RULE_BASED_LABEL}
        </Badge>
        {dismissed.length > 0 ? (
          <Button variant="link" size="sm" onClick={onRestore}>
            Show {dismissed.length} dismissed
          </Button>
        ) : null}
      </div>
      {notice ? (
        <p
          role="note"
          className={`rounded-xl border p-3 text-sm ${notice.tone === 'warning' ? 'border-status-warning-foreground/30 bg-status-warning text-status-warning-foreground' : 'bg-card text-muted-foreground'}`}
        >
          {notice.text}
        </p>
      ) : null}
      {list.stale ? (
        <p role="alert" className="rounded-xl border border-destructive/40 p-3 text-sm text-destructive">
          This list is out of date: availability changed or the event moved. Build the list again.
        </p>
      ) : null}
      {aiAssisted && list.note ? <p className="text-sm text-muted-foreground">{list.note}</p> : null}

      {shown.length === 0 ? (
        <EmptyState
          icon={PackageSearch}
          title={list.lines.length === 0 ? 'No equipment needs yet' : 'Every line was dismissed'}
          description={
            list.lines.length === 0
              ? 'Add the equipment you need above, or accept a plan that lists it. Nothing is guessed.'
              : 'Show the dismissed lines to see them again.'
          }
          className="rounded-xl border border-dashed"
        />
      ) : (
        <>
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border bg-card p-4">
            <p className="text-sm">
              Estimated total for the list:{' '}
              <span className="font-medium">{formatMoney(list.grandTotal, list.currency)}</span>
              {list.totalShortage > 0 ? (
                <span className="text-status-warning-foreground"> · {list.totalShortage} unit(s) short</span>
              ) : null}
            </p>
            {canRequest && !list.stale ? (
              <ConfirmDialog
                trigger={<Button disabled={request.isPending || requestable.length === 0}>Request all</Button>}
                title={`Request ${String(requestable.length)} allocation${requestable.length === 1 ? '' : 's'}?`}
                description="Each line is held on its own: a line that is short or refused changes nothing and does not stop the others. A hold lasts 72 hours; if a resource manager has not confirmed it by then it expires and the equipment is released."
                confirmLabel="Request all"
                onConfirm={() => void send(requestable)}
              />
            ) : null}
          </div>
          <ol className="flex flex-col gap-4" aria-label="Equipment lines">
            {shown.map((line) => (
              <LineCard
                key={line.needKey}
                line={line}
                list={list}
                edits={edits}
                onEdit={(key, value) => {
                  setEdits({ ...edits, [key]: value })
                }}
                result={results[line.needKey]}
                canRequest={canRequest && !list.stale}
                pending={request.isPending}
                requestable={requestable.includes(line)}
                onRequest={() => void send([line])}
                onDismiss={onDismiss}
              />
            ))}
          </ol>
        </>
      )}
    </Section>
  )
}

function LineCard({
  line,
  list,
  edits,
  onEdit,
  result,
  canRequest,
  pending,
  requestable,
  onRequest,
  onDismiss,
}: {
  line: ResourceLine
  list: ResourceProposal
  edits: Edits
  onEdit: (key: string, value: string) => void
  result: ResourceAllocationResponse['lines'][number] | undefined
  canRequest: boolean
  pending: boolean
  requestable: boolean
  onRequest: () => void
  onDismiss: (needKey: string) => void
}) {
  const aiAssisted = list.provenance === 'ai_assisted'
  const held = result?.outcome === 'held'
  return (
    <li className="flex flex-col gap-3 rounded-xl border bg-card p-5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="flex flex-col">
          <span className="font-medium">{line.label}</span>
          <span className="text-xs text-muted-foreground">
            Suggested {line.baselineQuantity} (allowed {line.band.min}–{line.band.max}) ·{' '}
            {line.source === 'plan'
              ? 'from your plan'
              : line.source === 'request'
                ? 'from your request'
                : 'added by you'}
          </span>
        </span>
        <span className="flex items-center gap-2">
          {line.status === 'shortage' ? (
            <Badge variant="destructive">
              <AlertTriangle className="size-3" aria-hidden="true" /> {line.shortage} short
            </Badge>
          ) : line.status === 'no_candidates' ? (
            <Badge variant="outline">No match</Badge>
          ) : (
            <Badge variant="outline">Available</Badge>
          )}
          {held ? <Badge>Held</Badge> : null}
        </span>
      </div>

      {line.status === 'no_candidates' ? (
        <p className="text-sm text-muted-foreground">
          {line.note ?? 'Nothing in the equipment catalog matches this need.'}
        </p>
      ) : (
        <ul className="flex flex-col gap-3" aria-label={`Items for ${line.label}`}>
          {line.items.map((item) => {
            const key = editKey(line.needKey, item.equipmentId)
            const edited = edits[key] !== undefined && edits[key] !== String(item.quantity)
            const invalid = edits[key] !== undefined && quantityOf(line, item, edits) === undefined
            return (
              <li key={item.equipmentId} className="flex flex-col gap-1 rounded-lg border p-3 text-sm">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span className="font-medium">
                    {item.rank}. {item.name}
                  </span>
                  <span className="text-xs text-muted-foreground">
                    {item.category}
                    {item.isSerialized ? ' · serialized' : ''}
                  </span>
                </div>
                <div className="flex flex-wrap items-end gap-4">
                  <div className="flex flex-col gap-1">
                    <Label htmlFor={`qty-${key}`} className="text-xs">
                      Quantity
                    </Label>
                    <Input
                      id={`qty-${key}`}
                      className="w-24"
                      inputMode="numeric"
                      aria-label={`Quantity of ${item.name} for ${line.label}`}
                      aria-invalid={invalid}
                      disabled={held}
                      value={edits[key] ?? String(item.quantity)}
                      onChange={(e) => {
                        onEdit(key, e.target.value)
                      }}
                    />
                  </div>
                  <dl className="grid grid-cols-3 gap-x-4 text-xs">
                    <div>
                      <dt className="text-muted-foreground">Free at peak</dt>
                      <dd className="tabular-nums">
                        {item.available} of {item.capacity}
                      </dd>
                    </div>
                    <div>
                      <dt className="text-muted-foreground">Rate per day</dt>
                      <dd className="tabular-nums">{formatMoney(item.dailyRate, item.currency)}</dd>
                    </div>
                    <div>
                      <dt className="text-muted-foreground">
                        Cost ({item.days} day{item.days === 1 ? '' : 's'})
                      </dt>
                      <dd className="tabular-nums">{formatMoney(item.lineCost, item.currency)}</dd>
                    </div>
                  </dl>
                </div>
                {edited ? (
                  <p className="text-xs text-muted-foreground">
                    The cost above is for the suggested quantity ({item.quantity}); the hold shows the exact cost.
                  </p>
                ) : null}
                {invalid ? (
                  <p role="alert" className="text-xs text-destructive">
                    Enter a whole number of 1 or more.
                  </p>
                ) : null}
                {item.shortage > 0 ? (
                  <p className="text-xs text-status-warning-foreground">
                    Only {item.available} free at the busiest moment: {item.shortage} short. A request for this line
                    will be refused unless stock frees up.
                  </p>
                ) : null}
                {item.heldByEvent > 0 ? (
                  <p className="text-xs text-muted-foreground">
                    {item.heldByEvent} already held or confirmed for this event.
                  </p>
                ) : null}
                {aiAssisted && item.reason ? <p>{item.reason}</p> : null}
                {aiAssisted && item.caveats.length > 0 ? (
                  <ul className="list-disc pl-5 text-xs text-muted-foreground">
                    {item.caveats.map((c) => (
                      <li key={c}>{c}</li>
                    ))}
                  </ul>
                ) : null}
                {aiAssisted && item.substitutionNote ? (
                  <p className="text-xs text-muted-foreground">Substitution: {item.substitutionNote}</p>
                ) : null}
              </li>
            )
          })}
        </ul>
      )}

      {line.alternatives.length > 0 ? (
        <p className="text-xs text-muted-foreground">
          Also matched: {line.alternatives.map((a) => `${a.name} (${String(a.available)} free)`).join(', ')}
        </p>
      ) : null}
      {aiAssisted && line.note ? <p className="text-sm text-muted-foreground">{line.note}</p> : null}
      {result ? <Outcome result={result} currency={list.currency} /> : null}

      <div className="mt-1 flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm font-medium">Line total {formatMoney(line.lineTotal, list.currency)}</p>
        <div className="flex items-center gap-2">
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              onDismiss(line.needKey)
            }}
          >
            Dismiss
          </Button>
          {canRequest && line.items.length > 0 && !held ? (
            <ConfirmDialog
              trigger={
                <Button size="sm" disabled={pending || !requestable}>
                  Request allocation
                </Button>
              }
              title={`Request a hold for ${line.label}?`}
              description="The items are held for the event's dates. A hold lasts 72 hours: if a resource manager has not confirmed it by then it expires and the equipment is released. Nothing is confirmed or checked out."
              confirmLabel="Request allocation"
              onConfirm={onRequest}
            />
          ) : null}
        </div>
      </div>
    </li>
  )
}

function Outcome({ result, currency }: { result: ResourceAllocationResponse['lines'][number]; currency: string }) {
  if (result.outcome === 'held') {
    return (
      <p role="status" className="rounded-lg border p-3 text-sm">
        Held: {result.holds.map((h) => `${String(h.quantity)} × ${h.equipmentName}`).join(', ')}
        {result.total ? ` (${formatMoney(result.total, currency)})` : ''}
        {result.holds[0]?.holdExpiresAt ? `. Expires ${formatDateTime(result.holds[0].holdExpiresAt, 'UTC')} UTC` : ''}.
        A resource manager still has to confirm it.
      </p>
    )
  }
  return (
    <p role="alert" className="rounded-lg border border-destructive/40 p-3 text-sm text-destructive">
      {result.outcome === 'shortage' ? 'Not held: not enough is free any more.' : 'Not held.'} {result.message ?? ''}{' '}
      Nothing was changed for this line.
    </p>
  )
}
