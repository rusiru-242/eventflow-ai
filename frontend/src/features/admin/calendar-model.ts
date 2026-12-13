/** Pure date logic of the booking calendar: which days a week or month view shows and what falls on each. */

export type EntryKind = 'Held' | 'Confirmed' | 'Blocked'

export interface CalendarEntry {
  id: string
  kind: EntryKind
  title: string
  from: string
  to: string
  holdExpiresAt?: string | null
}

export type CalendarView = 'week' | 'month'

/** Days are handled as `YYYY-MM-DD` keys; arithmetic is in UTC so no daylight-saving shift can skip a day. */
export function addDays(key: string, days: number): string {
  const date = new Date(`${key}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() + days)
  return date.toISOString().slice(0, 10)
}

export function addMonths(key: string, months: number): string {
  const date = new Date(`${key.slice(0, 7)}-01T00:00:00Z`)
  date.setUTCMonth(date.getUTCMonth() + months)
  return date.toISOString().slice(0, 10)
}

/** Monday of the week containing the day. */
export function weekStart(key: string): string {
  const day = new Date(`${key}T00:00:00Z`).getUTCDay()
  return addDays(key, -((day + 6) % 7))
}

/** The days of the view: 7 for a week; whole weeks covering the month for a month. */
export function viewDays(view: CalendarView, anchor: string): string[] {
  if (view === 'week') {
    const start = weekStart(anchor)
    return Array.from({ length: 7 }, (_, i) => addDays(start, i))
  }
  const first = `${anchor.slice(0, 7)}-01`
  const start = weekStart(first)
  const end = addDays(weekStart(addDays(addMonths(first, 1), -1)), 7)
  const days: string[] = []
  for (let day = start; day < end; day = addDays(day, 1)) days.push(day)
  return days
}

/** The calendar day of an instant in a time zone. */
export function dayKey(iso: string | number, timeZone: string): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(
    new Date(iso),
  )
}

/** Entries touching the day (an entry ending at midnight does not spill into the next day). */
export function entriesOn(entries: readonly CalendarEntry[], day: string, timeZone: string): CalendarEntry[] {
  return entries
    .filter((e) => dayKey(e.from, timeZone) <= day && dayKey(Date.parse(e.to) - 1, timeZone) >= day)
    .sort((a, b) => a.from.localeCompare(b.from))
}

/** "Expires in 2 h 5 min", or "Expired". */
export function holdCountdown(expiresAt: string, now: number): string {
  const minutes = Math.floor((Date.parse(expiresAt) - now) / 60_000)
  if (minutes < 0) return 'Expired'
  const days = Math.floor(minutes / 1440)
  const hours = Math.floor((minutes % 1440) / 60)
  if (days > 0) return `Expires in ${String(days)} d ${String(hours)} h`
  if (hours > 0) return `Expires in ${String(hours)} h ${String(minutes % 60)} min`
  return `Expires in ${String(minutes)} min`
}
