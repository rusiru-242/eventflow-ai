import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type VenueSearchParams, type VenuesParams } from '@/lib/api/query-keys'
import {
  ifMatch,
  toQuery,
  type Availability,
  type Venue,
  type VenueBlock,
  type VenueBlockInput,
  type VenueFeature,
  type VenueFeatureInput,
  type VenueInput,
  type VenueSearchPage,
  type VenueSummaryPage,
} from '@/lib/api/types'

const VENUES = '/api/v1/venues'
const FEATURES = '/api/v1/venue-features'

function featureList(codes: string[] | undefined): string | undefined {
  return codes && codes.length > 0 ? codes.join(',') : undefined
}

// ---- Queries -------------------------------------------------------------------------------------------------

/** Venues (needs `venues.read`). Every caller sees every venue; `canManage` on the detail says who may edit it. */
export function useVenues(params: VenuesParams = {}) {
  return useQuery({
    queryKey: queryKeys.venues.list(params),
    queryFn: ({ signal }) =>
      apiRequest<VenueSummaryPage>(`${VENUES}${toQuery({ ...params, features: featureList(params.features) })}`, {
        signal,
      }),
  })
}

export function useVenue(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.venues.detail(id ?? ''),
    queryFn: ({ signal }) => apiRequest<Venue>(`${VENUES}/${id ?? ''}`, { signal }),
    enabled: Boolean(id),
  })
}

/**
 * Active venues free for the whole window, with a price estimate each. Pass `undefined` to wait until the caller
 * has picked a window. Errors to expect: `validation` (window longer than 31 days, `to` before `from`).
 */
export function useVenueSearch(params: VenueSearchParams | undefined) {
  return useQuery({
    queryKey: queryKeys.venues.search(params ?? { from: '', to: '' }),
    queryFn: ({ signal }) =>
      apiRequest<VenueSearchPage>(
        `${VENUES}/search${toQuery({ ...params, features: featureList(params?.features) })}`,
        { signal },
      ),
    enabled: Boolean(params?.from && params.to),
  })
}

/**
 * Busy intervals of a venue in a window (at most 92 days). When `detailed` is false (the caller cannot manage the
 * venue) the intervals carry only `kind`, `from` and `to`: no event, organizer or block reason.
 */
export function useVenueAvailability(id: string | undefined, from: string | undefined, to: string | undefined) {
  return useQuery({
    queryKey: queryKeys.venues.availability(id ?? '', from ?? '', to ?? ''),
    queryFn: ({ signal }) =>
      apiRequest<Availability>(`${VENUES}/${id ?? ''}/availability${toQuery({ from, to })}`, { signal }),
    enabled: Boolean(id && from && to),
  })
}

/** Maintenance and other blocks of a venue the caller manages (403 otherwise). */
export function useVenueBlocks(id: string | undefined, from?: string, to?: string) {
  return useQuery({
    queryKey: queryKeys.venues.blocks(id ?? '', from, to),
    queryFn: ({ signal }) =>
      apiRequest<VenueBlock[]>(`${VENUES}/${id ?? ''}/blocks${toQuery({ from, to })}`, { signal }),
    enabled: Boolean(id),
  })
}

export function useVenueFeatures() {
  return useQuery({
    queryKey: queryKeys.venueFeatures,
    queryFn: ({ signal }) => apiRequest<VenueFeature[]>(FEATURES, { signal }),
    staleTime: 10 * 60_000,
  })
}

// ---- Mutations -----------------------------------------------------------------------------------------------

function refreshVenue(queryClient: QueryClient, venue: Venue) {
  queryClient.setQueryData(queryKeys.venues.detail(venue.id), venue)
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.venues.listAll }),
    queryClient.invalidateQueries({ queryKey: queryKeys.venues.searchAll }),
  ])
}

/** Errors to expect: `validation` (including unknown feature ids), `currency-not-allowed`. */
export function useCreateVenue() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: VenueInput) => apiRequest<Venue>(VENUES, { method: 'POST', body: input }),
    onSuccess: (created) => refreshVenue(queryClient, created),
  })
}

export interface UpdateVenueVariables {
  id: string
  /** `version` of the venue as last read (If-Match is required): a stale version fails with 412. */
  version: string
  input: VenueInput
}

export function useUpdateVenue() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version, input }: UpdateVenueVariables) =>
      apiRequest<Venue>(`${VENUES}/${id}`, { method: 'PUT', body: input, headers: ifMatch(version) }),
    onSuccess: (updated) => refreshVenue(queryClient, updated),
  })
}

/** Assigns (or, with `managerId: null`, removes) the venue's manager. Needs `users.manage`; `not-a-venue-manager`. */
export function useAssignVenueManager() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, managerId, version }: { id: string; managerId: string | null; version?: string }) =>
      apiRequest<Venue>(`${VENUES}/${id}/manager`, {
        method: 'PUT',
        body: { managerId },
        headers: version ? ifMatch(version) : undefined,
      }),
    onSuccess: (updated) => refreshVenue(queryClient, updated),
  })
}

/** Soft-deletes a venue. Fails with 409 `venue-in-use` while a future confirmed reservation or live hold exists. */
export function useDeleteVenue() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version?: string }) =>
      apiRequest<undefined>(`${VENUES}/${id}`, { method: 'DELETE', headers: version ? ifMatch(version) : undefined }),
    onSuccess: (_, { id }) => {
      queryClient.removeQueries({ queryKey: queryKeys.venues.detail(id) })
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.listAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.searchAll }),
      ])
    },
  })
}

function useBlockMutation<TVariables extends { venueId: string }, TResult>(
  mutationFn: (variables: TVariables) => Promise<TResult>,
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (_, { venueId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.blocksAll(venueId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.availabilityAll(venueId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.searchAll }),
      ]),
  })
}

/**
 * Blocks a window (maintenance, private use). Errors to expect: `block-overlap` (another block),
 * `venue-block-conflict` (a live reservation; the problem's `conflict` has the clashing window).
 */
export function useCreateVenueBlock() {
  return useBlockMutation(({ venueId, input }: { venueId: string; input: VenueBlockInput }) =>
    apiRequest<VenueBlock>(`${VENUES}/${venueId}/blocks`, { method: 'POST', body: input }),
  )
}

export function useDeleteVenueBlock() {
  return useBlockMutation(({ venueId, blockId }: { venueId: string; blockId: string }) =>
    apiRequest<undefined>(`${VENUES}/${venueId}/blocks/${blockId}`, { method: 'DELETE' }),
  )
}

function useFeatureMutation<TVariables, TResult>(mutationFn: (variables: TVariables) => Promise<TResult>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.venueFeatures }),
        queryClient.invalidateQueries({ queryKey: queryKeys.venues.all }),
      ]),
  })
}

/** Errors to expect: `duplicate-code`. */
export function useCreateVenueFeature() {
  return useFeatureMutation((input: VenueFeatureInput) =>
    apiRequest<VenueFeature>(FEATURES, { method: 'POST', body: input }),
  )
}

export function useUpdateVenueFeature() {
  return useFeatureMutation(({ id, input }: { id: string; input: VenueFeatureInput }) =>
    apiRequest<VenueFeature>(`${FEATURES}/${id}`, { method: 'PUT', body: input }),
  )
}

/** Errors to expect: `feature-in-use` while any venue lists the feature. */
export function useDeleteVenueFeature() {
  return useFeatureMutation(({ id }: { id: string }) =>
    apiRequest<undefined>(`${FEATURES}/${id}`, { method: 'DELETE' }),
  )
}
