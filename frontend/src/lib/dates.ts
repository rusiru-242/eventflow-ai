/**
 * Date formatting for events. The API sends UTC instants plus the event's IANA time zone; pages show the time
 * where the event happens and, when that differs, the viewer's local time too.
 */

const viewerZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'

function format(iso: string, timeZone: string, options: Intl.DateTimeFormatOptions): string {
  try {
    return new Intl.DateTimeFormat(undefined, { timeZone, ...options }).format(new Date(iso))
  } catch {
    // An unknown zone name: fall back to UTC rather than failing the page.
    return new Intl.DateTimeFormat(undefined, { timeZone: 'UTC', ...options }).format(new Date(iso))
  }
}

const DATE_TIME: Intl.DateTimeFormatOptions = {
  weekday: 'short',
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
}

/** "Sat, 14 Mar 2027, 18:00" in the given zone. */
export function formatDateTime(iso: string, timeZone: string): string {
  return format(iso, timeZone, DATE_TIME)
}

export function formatTime(iso: string, timeZone: string): string {
  return format(iso, timeZone, { hour: '2-digit', minute: '2-digit' })
}

export function formatDate(iso: string, timeZone: string): string {
  return format(iso, timeZone, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' })
}

/** Offset of a zone at an instant, e.g. "GMT+5:30". */
export function zoneName(iso: string, timeZone: string): string {
  try {
    const parts = new Intl.DateTimeFormat(undefined, { timeZone, timeZoneName: 'shortOffset' }).formatToParts(
      new Date(iso),
    )
    return parts.find((part) => part.type === 'timeZoneName')?.value ?? timeZone
  } catch {
    return timeZone
  }
}

/** True when the viewer's zone shows a different wall-clock time than the event's zone at that instant. */
export function differsFromViewer(iso: string, timeZone: string): boolean {
  return formatDateTime(iso, timeZone) !== formatDateTime(iso, viewerZone())
}

export interface EventWhen {
  /** Start and end where the event happens, e.g. "Sat, 14 Mar 2027, 18:00 – 21:00 (GMT+5:30)". */
  local: string
  /** The same in the viewer's zone, or null when it is the same wall-clock time. */
  viewer: string | null
}

export function eventWhen(startsAt: string, endsAt: string | null | undefined, timeZone: string): EventWhen {
  const range = (zone: string) => {
    const start = formatDateTime(startsAt, zone)
    if (!endsAt) return `${start} (${zoneName(startsAt, zone)})`
    const sameDay = formatDate(startsAt, zone) === formatDate(endsAt, zone)
    const end = sameDay ? formatTime(endsAt, zone) : formatDateTime(endsAt, zone)
    return `${start} – ${end} (${zoneName(startsAt, zone)})`
  }
  return { local: range(timeZone), viewer: differsFromViewer(startsAt, timeZone) ? range(viewerZone()) : null }
}

/** "5 minutes ago", "in 3 days". */
export function relativeTime(iso: string, now: number = Date.now()): string {
  const seconds = Math.round((Date.parse(iso) - now) / 1000)
  const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })
  const units: [Intl.RelativeTimeFormatUnit, number][] = [
    ['year', 31_536_000],
    ['month', 2_592_000],
    ['week', 604_800],
    ['day', 86_400],
    ['hour', 3_600],
    ['minute', 60],
  ]
  for (const [unit, size] of units) {
    if (Math.abs(seconds) >= size) return rtf.format(Math.round(seconds / size), unit)
  }
  return rtf.format(seconds, 'second')
}

/** A money string from the API ("1500.00") with its currency, e.g. "LKR 1,500.00"; zero is "Free". */
export function formatMoney(amount: string, currency: string): string {
  const value = Number(amount)
  if (!Number.isFinite(value)) return `${currency} ${amount}`
  if (value === 0) return 'Free'
  try {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency, currencyDisplay: 'code' }).format(value)
  } catch {
    return `${currency} ${value.toFixed(2)}`
  }
}
