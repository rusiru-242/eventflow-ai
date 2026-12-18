import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import type { VenueShortlist } from '@/lib/api/types'

/** How often a queued or running venue run is asked again. */
const POLL_MS = 2000

/** What the organizer tunes. Empty values mean "use the event's own". */
export interface VenueFilters {
  attendees?: number
  budgetSharePercent?: number
  features: readonly string[]
  setupMinutes?: number
  teardownMinutes?: number
}

/** `rules`: always the rule-based list. `latest`: the latest validated AI shortlist when there is one. */
export type ShortlistSource = 'rules' | 'latest'

function search(filters: VenueFilters, source: ShortlistSource): string {
  const query = new URLSearchParams()
  if (filters.attendees) query.set('attendees', String(filters.attendees))
  if (filters.budgetSharePercent) query.set('budgetSharePercent', String(filters.budgetSharePercent))
  for (const feature of filters.features) query.append('feature', feature)
  if (filters.setupMinutes) query.set('setupMinutes', String(filters.setupMinutes))
  if (filters.teardownMinutes) query.set('teardownMinutes', String(filters.teardownMinutes))
  query.set('source', source)
  return `?${query.toString()}`
}

export const isAiBusy = (state: string | undefined) => state === 'queued' || state === 'running'

export function useVenueShortlist(eventId: string, filters: VenueFilters, source: ShortlistSource, enabled: boolean) {
  return useQuery({
    queryKey: queryKeys.venueShortlist(eventId, { ...filters, source }),
    queryFn: ({ signal }) =>
      apiRequest<VenueShortlist>(
        `/api/v1/events/${encodeURIComponent(eventId)}/venue-shortlist/${search(filters, source)}`,
        {
          signal,
        },
      ),
    enabled,
    refetchInterval: (query) => (isAiBusy(query.state.data?.ai.state) ? POLL_MS : false),
  })
}

/** Asks the venue agent to improve the shortlist. 409 `no-candidates`, 409 while another run is active, 501 `ai-not-enabled`. */
export function useQueueVenueRun(eventId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (filters: VenueFilters) =>
      apiRequest<{ runId: string; candidates: number }>(
        `/api/v1/events/${encodeURIComponent(eventId)}/venue-shortlist/runs`,
        {
          method: 'POST',
          body: {
            attendees: filters.attendees ?? null,
            budgetSharePercent: filters.budgetSharePercent ?? null,
            requiredFeatures: [...filters.features],
            setupMinutes: filters.setupMinutes ?? 0,
            teardownMinutes: filters.teardownMinutes ?? 0,
          },
        },
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: ['venue-shortlist', eventId] }),
  })
}
