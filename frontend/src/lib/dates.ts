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

const WALL_CLOCK: Intl.DateTimeFormatOptions = {
  hourCycle: 'h23',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
}

/** The zone's offset from UTC at an instant, in minutes (e.g. 330 for Asia/Colombo). */
function offsetMinutes(instant: number, timeZone: string): number {
  const parts = new Intl.DateTimeFormat('en-US', { ...WALL_CLOCK, timeZone }).formatToParts(new Date(instant))
  const get = (type: Intl.DateTimeFormatPartTypes) => Number(parts.find((part) => part.type === type)?.value ?? 0)
  const wall = Date.UTC(get('year'), get('month') - 1, get('day'), get('hour'), get('minute'), get('second'))
  return Math.round((wall - Math.floor(instant / 1000) * 1000) / 60_000)
}

const LOCAL_INPUT = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/

/**
 * A wall-clock time from an `<input type="datetime-local">` ("2027-03-14T18:00") read in the event's zone, as the
 * UTC instant the API expects ("2027-03-14T12:30:00Z"). Returns null for an empty or malformed value. In a DST gap
 * the time moves forward by the gap, like most calendars.
 */
export function zonedLocalToUtc(local: string, timeZone: string): string | null {
  const match = LOCAL_INPUT.exec(local)
  if (!match) return null
  const [, y, mo, d, h, mi] = match.map(Number) as [number, number, number, number, number, number]
  const wall = Date.UTC(y, mo - 1, d, h, mi)
  try {
    const first = wall - offsetMinutes(wall, timeZone) * 60_000
    const instant = wall - offsetMinutes(first, timeZone) * 60_000
    return new Date(instant).toISOString().replace('.000Z', 'Z')
  } catch {
    return null
  }
}

/** The reverse of {@link zonedLocalToUtc}: a UTC instant as a datetime-local value in the zone. */
export function utcToZonedLocal(iso: string, timeZone: string): string {
  const instant = Date.parse(iso)
  try {
    return new Date(instant + offsetMinutes(instant, timeZone) * 60_000).toISOString().slice(0, 16)
  } catch {
    return new Date(instant).toISOString().slice(0, 16)
  }
}
