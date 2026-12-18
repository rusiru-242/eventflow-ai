import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys } from '@/lib/api/query-keys'
import { idempotencyKeyFor, type ResourceAllocationResponse, type ResourceProposal } from '@/lib/api/types'

/** How often a queued or running equipment run is asked again. */
const POLL_MS = 2000

/** A need the organizer typed: a category or item as they would say it, and optionally how many. */
export interface NeedEntry {
  category: string
  quantity?: number
}

/** What the organizer tunes. Empty values mean "use the event's own". */
export interface ResourceFilters {
  attendees?: number
  setupMinutes?: number
  teardownMinutes?: number
  needs: readonly NeedEntry[]
}

/** `rules`: always the rule-based list. `latest`: the latest validated AI list when there is one. */
export type ResourceSource = 'rules' | 'latest'

function search(filters: ResourceFilters, source: ResourceSource): string {
  const query = new URLSearchParams()
  if (filters.attendees) query.set('attendees', String(filters.attendees))
  if (filters.setupMinutes) query.set('setupMinutes', String(filters.setupMinutes))
  if (filters.teardownMinutes) query.set('teardownMinutes', String(filters.teardownMinutes))
  for (const need of filters.needs)
    query.append('need', need.quantity ? `${need.category}:${String(need.quantity)}` : need.category)
  query.set('source', source)
  return `?${query.toString()}`
}

export const isResourceAiBusy = (state: string | undefined) => state === 'queued' || state === 'running'

/** "Chairs: 100, microphones" → needs. Entries without a usable name are dropped. */
export function parseNeeds(text: string): NeedEntry[] {
  return text
    .split(/[,\n]/)
    .map((part) => part.trim())
    .filter(Boolean)
    .map((part) => {
      const at = part.lastIndexOf(':')
      const quantity = at > 0 ? Number.parseInt(part.slice(at + 1), 10) : Number.NaN
      return Number.isFinite(quantity) && quantity > 0
        ? { category: part.slice(0, at).trim(), quantity }
        : { category: part.replaceAll(':', ' ').trim() }
    })
    .filter((need) => need.category.length > 0)
}

export function useResourceProposal(
  eventId: string,
  filters: ResourceFilters,
  source: ResourceSource,
  enabled: boolean,
) {
  return useQuery({
    queryKey: queryKeys.resourceProposal(eventId, { ...filters, source }),
    queryFn: ({ signal }) =>
      apiRequest<ResourceProposal>(
        `/api/v1/events/${encodeURIComponent(eventId)}/resource-proposal/${search(filters, source)}`,
        { signal },
      ),
    enabled,
    refetchInterval: (query) => (isResourceAiBusy(query.state.data?.ai.state) ? POLL_MS : false),
  })
}

/** Asks the resource agent to improve the list. 409 `no-candidates`, 409 while another equipment run is active, 501. */
export function useQueueResourceRun(eventId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (filters: ResourceFilters) =>
      apiRequest<{ runId: string; needs: number; candidates: number }>(
        `/api/v1/events/${encodeURIComponent(eventId)}/resource-proposal/runs`,
        {
          method: 'POST',
          body: {
            attendees: filters.attendees ?? null,
            setupMinutes: filters.setupMinutes ?? 0,
            teardownMinutes: filters.teardownMinutes ?? 0,
            needs: filters.needs.map((n) => ({ category: n.category, quantity: n.quantity ?? null })),
          },
        },
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: ['resource-proposal', eventId] }),
  })
}

export interface AllocationVariables {
  lines: { needKey: string; items: { equipmentId: string; quantity: number }[] }[]
  setupMinutes: number
  teardownMinutes: number
}

/** Requests holds for need lines, each line on its own. Every call carries its own Idempotency-Key. */
export function useRequestAllocations(eventId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: AllocationVariables) =>
      apiRequest<ResourceAllocationResponse>(
        `/api/v1/events/${encodeURIComponent(eventId)}/resource-proposal/allocations`,
        { method: 'POST', body: variables, headers: idempotencyKeyFor(variables) },
      ),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: ['resource-proposal', eventId] })
      void queryClient.invalidateQueries({ queryKey: queryKeys.allocations.forEvent(eventId) })
      void queryClient.invalidateQueries({ queryKey: queryKeys.allocations.all })
    },
  })
}
