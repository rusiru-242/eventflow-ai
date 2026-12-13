import { Ban, ChevronLeft, ChevronRight, CircleCheck, Clock } from 'lucide-react'
import { Button } from '@/components/ui/button'
import {
  addDays,
  addMonths,
  dayKey,
  entriesOn,
  holdCountdown,
  viewDays,
  type CalendarEntry,
  type CalendarView,
  type EntryKind,
} from '@/features/admin/calendar-model'
import { useNow } from '@/features/admin/use-now'
import { formatDate, formatTime } from '@/lib/dates'
import { cn } from '@/lib/utils'

/** Held, confirmed and blocked differ by icon, text and border style, never by colour alone. */
const KINDS: Record<EntryKind, { icon: typeof Clock; className: string }> = {
  Held: { icon: Clock, className: 'border-dashed bg-status-warning text-status-warning-foreground' },
  Confirmed: { icon: CircleCheck, className: 'border-solid bg-status-success text-status-success-foreground' },
  Blocked: { icon: Ban, className: 'border-double border-4 bg-status-neutral text-status-neutral-foreground' },
}

export function CalendarEntryCard({
  entry,
  timeZone,
  now,
  onSelect,
}: {
  entry: CalendarEntry
  timeZone: string
  now: number
  onSelect?: ((entry: CalendarEntry) => void) | undefined
}) {
  const { icon: Icon, className } = KINDS[entry.kind]
  const content = (
    <>
      <span className="flex items-center gap-1 font-medium">
        <Icon className="size-3 shrink-0" aria-hidden="true" />
        {entry.kind}
      </span>
      <span className="block break-words">{entry.title}</span>
      <span className="block">
        {formatTime(entry.from, timeZone)}–{formatTime(entry.to, timeZone)}
      </span>
      {entry.kind === 'Held' && entry.holdExpiresAt ? (
        <span className="block">{holdCountdown(entry.holdExpiresAt, now)}</span>
      ) : null}
    </>
  )
  const style = cn('w-full rounded-md border p-1.5 text-left text-xs', className)
  return onSelect ? (
    <button
      type="button"
      className={cn(style, 'focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none')}
      onClick={() => {
        onSelect(entry)
      }}
    >
      {content}
    </button>
  ) : (
    <div className={style}>{content}</div>
  )
}

interface BookingCalendarProps {
  view: CalendarView
  anchor: string
  onChange: (view: CalendarView, anchor: string) => void
  entries: readonly CalendarEntry[]
  timeZone: string
  onSelect?: (entry: CalendarEntry) => void
}

/** A week or month of bookings. On narrow screens the days stack; empty days are hidden in the month view. */
export function BookingCalendar({ view, anchor, onChange, entries, timeZone, onSelect }: BookingCalendarProps) {
  const now = useNow()
  const days = viewDays(view, anchor)
  const today = dayKey(now, timeZone)
  const move = (direction: 1 | -1) => {
    onChange(view, view === 'week' ? addDays(anchor, 7 * direction) : addMonths(anchor, direction))
  }
  const noon = (day: string) => `${day}T12:00:00Z`
  const title =
    view === 'week'
      ? `${formatDate(noon(days[0] ?? anchor), 'UTC')} – ${formatDate(noon(days[6] ?? anchor), 'UTC')}`
      : new Intl.DateTimeFormat(undefined, { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(
          new Date(noon(anchor)),
        )

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="icon"
            aria-label={`Previous ${view}`}
            onClick={() => {
              move(-1)
            }}
          >
            <ChevronLeft aria-hidden="true" />
          </Button>
          <Button
            variant="outline"
            size="icon"
            aria-label={`Next ${view}`}
            onClick={() => {
              move(1)
            }}
          >
            <ChevronRight aria-hidden="true" />
          </Button>
          <p className="font-medium" aria-live="polite">
            {title}
          </p>
        </div>
        <div className="flex gap-1" role="group" aria-label="Calendar view">
          {(['week', 'month'] as const).map((option) => (
            <Button
              key={option}
              size="sm"
              variant={view === option ? 'default' : 'outline'}
              aria-pressed={view === option}
              onClick={() => {
                onChange(option, anchor)
              }}
            >
              {option === 'week' ? 'Week' : 'Month'}
            </Button>
          ))}
        </div>
      </div>
      <p className="text-xs text-muted-foreground">Times are in {timeZone}.</p>
      <ol className="grid grid-cols-1 gap-2 md:grid-cols-7" aria-label="Calendar days">
        {days.map((day) => {
          const list = entriesOn(entries, day, timeZone)
          const outside = view === 'month' && day.slice(0, 7) !== anchor.slice(0, 7)
          return (
            <li
              key={day}
              aria-label={formatDate(noon(day), 'UTC')}
              className={cn(
                'flex min-h-24 min-w-0 flex-col gap-1 rounded-lg border bg-card p-2',
                outside && 'bg-muted',
                day === today && 'border-primary',
                list.length === 0 && view === 'month' && 'max-md:hidden',
              )}
            >
              <span className="text-xs font-medium">
                <span className="md:hidden">{formatDate(noon(day), 'UTC')}</span>
                <span className="max-md:hidden" aria-hidden="true">
                  {view === 'week' ? formatDate(noon(day), 'UTC') : Number(day.slice(8))}
                </span>
                {day === today ? ' · today' : ''}
              </span>
              {list.map((entry) => (
                <CalendarEntryCard key={entry.id} entry={entry} timeZone={timeZone} now={now} onSelect={onSelect} />
              ))}
            </li>
          )
        })}
      </ol>
    </div>
  )
}
