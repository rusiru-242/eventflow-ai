import type { Readiness } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'

/** A readiness item's sentence, with its times (sent as separate UTC fields) in the event's time zone. */
export function readinessDetail(item: Readiness['items'][number], timeZone: string): string {
  if (item.startsAt && item.endsAt) {
    return `${formatDateTime(item.startsAt, timeZone)} to ${formatDateTime(item.endsAt, timeZone)}`
  }
  return item.detail
}
