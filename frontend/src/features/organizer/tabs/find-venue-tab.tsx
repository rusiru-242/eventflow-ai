import { Building2, CalendarX, Loader2, MapPin, Sparkles, Users } from 'lucide-react'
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
  isAiBusy,
  useQueueVenueRun,
  useVenueShortlist,
  type ShortlistSource,
  type VenueFilters,
} from '@/features/ai/venue-api'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { runMutation } from '@/features/organizer/feedback'
import { useEventReservations, useHoldVenue } from '@/features/reservations/api'
import { ApiError } from '@/lib/api-client'
import type { VenueShortlist, VenueShortlistEntry } from '@/lib/api/types'
import { formatDateTime, formatMoney } from '@/lib/dates'

const ACTIVE = new Set(['Held', 'Confirmed'])
const RESERVABLE = new Set(['Draft', 'ChangesRequested', 'PlanningFailed', 'ProposalReady'])

export const RULE_BASED_LABEL = 'Rule-based'
export const AI_ASSISTED_LABEL = 'AI-assisted — review before acting'

/** Dismissed venues are remembered in this browser only; the server keeps no such list. */
const storageKey = (eventId: string) => `eventflow.dismissed-venues.${eventId}`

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
  share: string
  features: string
  setup: string
  teardown: string
}

function toFilters(draft: Draft): VenueFilters {
  const attendees = numberOrUndefined(draft.attendees)
  const share = numberOrUndefined(draft.share)
  const setup = numberOrUndefined(draft.setup)
  const teardown = numberOrUndefined(draft.teardown)
  return {
    ...(attendees ? { attendees } : {}),
    ...(share ? { budgetSharePercent: share } : {}),
    features: draft.features
      .split(',')
      .map((f) => f.trim())
      .filter(Boolean),
    ...(setup ? { setupMinutes: setup } : {}),
    ...(teardown ? { teardownMinutes: teardown } : {}),
  }
}

function numberOrUndefined(text: string): number | undefined {
  const value = Number.parseInt(text, 10)
  return Number.isFinite(value) && value > 0 ? value : undefined
}

/** The reason an AI run did not produce a shortlist, in the words the organizer needs. */
function aiNotice(shortlist: VenueShortlist): { tone: 'info' | 'warning'; text: string } | null {
  const { state, message } = shortlist.ai
  switch (state) {
    case 'queued':
    case 'running':
      return {
        tone: 'info',
        text: 'The venue agent is scoring the shortlist. This list stays as it is until it finishes.',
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

export function FindVenueTab({ event, onReload }: TabProps) {
  const hasDates = Boolean(event.startsAt && event.endsAt)
  const reservations = useEventReservations(event.id)
  const active = reservations.data?.find((r) => ACTIVE.has(r.status))
  const reservable = RESERVABLE.has(event.status)

  const [draft, setDraft] = useState({ attendees: '', share: '', features: '', setup: '', teardown: '' })
  const [filters, setFilters] = useState<VenueFilters>({ features: [] })
  const [source, setSource] = useState<ShortlistSource>('latest')
  const shortlist = useVenueShortlist(event.id, filters, source, hasDates)
  const queue = useQueueVenueRun(event.id)
  const [dismissed, setDismissed] = useState(() => readDismissed(event.id))

  const apply = (next: ShortlistSource) => {
    setFilters(toFilters(draft))
    setSource(next)
  }

  const dismiss = (venueId: string) => {
    const next = [...new Set([...dismissed, venueId])]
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
        description="Venues are searched for the event's start and end time."
        action={
          <Button asChild variant="outline" size="sm">
            <Link to={`/organizer/events/${event.id}`}>Edit details</Link>
          </Button>
        }
        className="rounded-xl border border-dashed"
      />
    )
  }

  const busy = isAiBusy(shortlist.data?.ai.state)

  return (
    <div className="flex flex-col gap-8">
      {active ? (
        <div role="note" className="rounded-xl border bg-card p-4 text-sm">
          <span className="font-medium">{active.venueName}</span> is already{' '}
          {active.status === 'Held' ? 'held' : 'confirmed'} for this event. Release it on the{' '}
          <Link className="text-primary underline-offset-4 hover:underline" to={`/organizer/events/${event.id}/venues`}>
            Venue tab
          </Link>{' '}
          to hold another.
        </div>
      ) : null}
      <Section
        title="Find a venue"
        description="Filters narrow the list. Finding venues never reserves anything; a hold is always your decision."
      >
        <form
          className="grid gap-4 rounded-xl border bg-card p-5 sm:grid-cols-2 lg:grid-cols-3"
          onSubmit={(e) => {
            e.preventDefault()
            apply('rules')
          }}
        >
          <div className="flex flex-col gap-2">
            <Label htmlFor="fv-attendees">Attendees</Label>
            <Input
              id="fv-attendees"
              inputMode="numeric"
              placeholder={String(event.expectedAttendance)}
              value={draft.attendees}
              onChange={(e) => {
                setDraft({ ...draft, attendees: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fv-share">Budget share for the venue (%)</Label>
            <Input
              id="fv-share"
              inputMode="numeric"
              placeholder="50"
              value={draft.share}
              onChange={(e) => {
                setDraft({ ...draft, share: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fv-features">Required features</Label>
            <Input
              id="fv-features"
              placeholder="stage, wifi"
              value={draft.features}
              onChange={(e) => {
                setDraft({ ...draft, features: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fv-setup">Setup time before (minutes)</Label>
            <Input
              id="fv-setup"
              inputMode="numeric"
              placeholder="0"
              value={draft.setup}
              onChange={(e) => {
                setDraft({ ...draft, setup: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-col gap-2">
            <Label htmlFor="fv-teardown">Teardown time after (minutes)</Label>
            <Input
              id="fv-teardown"
              inputMode="numeric"
              placeholder="0"
              value={draft.teardown}
              onChange={(e) => {
                setDraft({ ...draft, teardown: e.target.value })
              }}
            />
          </div>
          <div className="flex flex-wrap items-end gap-2">
            <Button type="submit" disabled={shortlist.isFetching && source === 'rules'}>
              Find venues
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

      {shortlist.isPending ? (
        <LoadingState label="Searching venues…" />
      ) : shortlist.isError ? (
        <ErrorState error={shortlist.error} onRetry={() => void shortlist.refetch()} />
      ) : (
        <Results
          event={event}
          shortlist={shortlist.data}
          dismissed={dismissed}
          canHold={reservable && !active}
          onDismiss={dismiss}
          onRestore={restore}
          onHeld={onReload}
        />
      )}
    </div>
  )
}

function QueueError({ error }: { error: unknown }) {
  let text = 'The AI run could not be started. The rule-based list is still available.'
  if (error instanceof ApiError) {
    if (error.is('no-candidates')) text = 'No venue passed the filters, so there is nothing for the AI to improve.'
    else if (error.status === 409) text = 'Another AI run is still active for this event. Try again when it finishes.'
    else if (error.status === 501) text = 'The AI service is not connected. The rule-based list is still available.'
    else if (error.status === 429 || /quota/i.test(error.message)) text = 'AI quota reached, try later.'
  }
  return (
    <p role="alert" className="text-sm text-destructive">
      {text}
    </p>
  )
}

function Results({
  event,
  shortlist,
  dismissed,
  canHold,
  onDismiss,
  onRestore,
  onHeld,
}: {
  event: TabProps['event']
  shortlist: VenueShortlist
  dismissed: readonly string[]
  canHold: boolean
  onDismiss: (venueId: string) => void
  onRestore: () => void
  onHeld: () => void
}) {
  const notice = aiNotice(shortlist)
  const shown = shortlist.entries.filter((e) => !dismissed.includes(e.venueId))
  const aiAssisted = shortlist.provenance === 'ai_assisted'
  const x = shortlist.exclusions

  return (
    <Section
      title="Shortlist"
      description={`For ${formatDateTime(shortlist.window.from, event.timeZone)} to ${formatDateTime(shortlist.window.to, event.timeZone)}, ${String(shortlist.attendees)} guests${shortlist.budgetCeiling ? `, up to ${formatMoney(shortlist.budgetCeiling, shortlist.currency)}` : ''}.`}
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
      {shortlist.stale ? (
        <p role="alert" className="rounded-xl border border-destructive/40 p-3 text-sm text-destructive">
          This shortlist is out of date: a venue is no longer free or the event moved. Find venues again.
        </p>
      ) : null}
      {aiAssisted && shortlist.note ? <p className="text-sm text-muted-foreground">{shortlist.note}</p> : null}
      {shown.length === 0 ? (
        <EmptyState
          icon={Building2}
          title={shortlist.entries.length === 0 ? 'No venue matches' : 'Every venue was dismissed'}
          description={
            shortlist.entries.length === 0
              ? `Of ${String(x.considered)} venues: ${String(x.booked)} are booked or blocked, ${String(x.otherCurrency)} price in another currency, ${String(x.tooSmall)} are too small, ${String(x.tooLarge)} are far too large and ${String(x.overBudget)} cost more than the budget share. Loosen a filter or change the dates.`
              : 'Show the dismissed venues to see them again.'
          }
          className="rounded-xl border border-dashed"
        />
      ) : (
        <ol className="grid gap-4 md:grid-cols-2" aria-label="Venue shortlist">
          {shown.map((entry) => (
            <VenueCard
              key={entry.venueId}
              entry={entry}
              shortlist={shortlist}
              event={event}
              canHold={canHold && !shortlist.stale}
              aiAssisted={aiAssisted}
              onDismiss={onDismiss}
              onHeld={onHeld}
            />
          ))}
        </ol>
      )}
    </Section>
  )
}

function VenueCard({
  entry,
  shortlist,
  event,
  canHold,
  aiAssisted,
  onDismiss,
  onHeld,
}: {
  entry: VenueShortlistEntry
  shortlist: VenueShortlist
  event: TabProps['event']
  canHold: boolean
  aiAssisted: boolean
  onDismiss: (venueId: string) => void
  onHeld: () => void
}) {
  const hold = useHoldVenue()
  const available = entry.availability === 'available'
  const price = formatMoney(entry.price.amount, entry.price.currency)
  return (
    <li className="flex flex-col gap-3 rounded-xl border bg-card p-5">
      <div className="flex flex-col gap-1">
        <span className="flex flex-wrap items-center justify-between gap-2">
          <span className="font-medium">
            {entry.rank}. {entry.name}
          </span>
          <Badge variant={available ? 'outline' : 'destructive'}>
            {available ? 'Available' : 'No longer available'}
          </Badge>
        </span>
        <span className="inline-flex items-center gap-1 text-sm text-muted-foreground">
          <MapPin className="size-3.5" aria-hidden="true" />
          {entry.city}
        </span>
        <span className="inline-flex items-center gap-1 text-sm text-muted-foreground">
          <Users className="size-3.5" aria-hidden="true" />
          Seats {entry.capacity}
        </span>
        {entry.featureCodes.length > 0 ? (
          <span className="text-xs text-muted-foreground">{entry.featureCodes.join(' · ')}</span>
        ) : null}
      </div>
      <p className="text-sm font-medium">{price}</p>
      <dl className="grid grid-cols-4 gap-2 text-xs">
        {(
          [
            ['Capacity', `${String(entry.fit.capacity)}/40`],
            ['Price', `${String(entry.fit.price)}/30`],
            ['Features', `${String(entry.fit.features)}/30`],
            ['Score', String(Math.round(entry.score))],
          ] as const
        ).map(([label, value]) => (
          <div key={label} className="flex flex-col">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="tabular-nums">{value}</dd>
          </div>
        ))}
      </dl>
      {entry.missingFeatures.length > 0 ? (
        <p className="text-xs text-status-warning-foreground">Missing: {entry.missingFeatures.join(', ')}</p>
      ) : null}
      {aiAssisted && entry.reason ? <p className="text-sm">{entry.reason}</p> : null}
      {aiAssisted && entry.caveats.length > 0 ? (
        <ul className="list-disc pl-5 text-xs text-muted-foreground">
          {entry.caveats.map((caveat) => (
            <li key={caveat}>{caveat}</li>
          ))}
        </ul>
      ) : null}
      <div className="mt-auto flex items-center justify-end gap-2">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => {
            onDismiss(entry.venueId)
          }}
        >
          Dismiss
        </Button>
        {canHold && available ? (
          <ConfirmDialog
            trigger={
              <Button size="sm" disabled={hold.isPending}>
                Place hold
              </Button>
            }
            title={`Place a hold on ${entry.name}?`}
            description={`The venue is held for ${price} for ${formatDateTime(shortlist.window.from, event.timeZone)} to ${formatDateTime(shortlist.window.to, event.timeZone)}. A hold lasts 72 hours: if the venue's manager has not confirmed it by then it expires and the venue is released. Nothing else is booked.`}
            confirmLabel="Place hold"
            onConfirm={() => {
              void runMutation(
                hold.mutateAsync({
                  eventId: event.id,
                  venueId: entry.venueId,
                  from: shortlist.window.from,
                  to: shortlist.window.to,
                }),
                `${entry.name} is held for this event.`,
                onHeld,
              )
            }}
          />
        ) : null}
      </div>
    </li>
  )
}
