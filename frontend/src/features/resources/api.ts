import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import { queryKeys, type AllocationsParams, type AvailabilityItem, type EquipmentParams } from '@/lib/api/query-keys'
import {
  idempotencyKeyFor,
  ifMatch,
  toQuery,
  type Allocation,
  type AllocationCalendarPage,
  type AllocationItemInput,
  type AllocationSet,
  type BatchAvailability,
  type Equipment,
  type EquipmentAvailability,
  type EquipmentCategory,
  type EquipmentCategoryInput,
  type EquipmentInput,
  type EquipmentSummaryPage,
  type EquipmentUnit,
  type EquipmentUnitInput,
  type EquipmentUnitUpdate,
  type MovementList,
  type MovementRequest,
  type RecordedMovement,
  type ShortageReport,
  type StockAdjustment,
  type StockAdjustmentRequest,
} from '@/lib/api/types'

const CATEGORIES = '/api/v1/equipment-categories'
const EQUIPMENT = '/api/v1/equipment'
const ALLOCATIONS = '/api/v1/allocations'

/** `id:qty,id:qty`, the batch availability format. */
export function availabilityItems(items: AvailabilityItem[]): string {
  return items.map((i) => `${i.equipmentId}:${String(i.quantity)}`).join(',')
}

// ---- Catalogue queries (equipment.read) -----------------------------------------------------------------------

export function useEquipmentCategories() {
  return useQuery({
    queryKey: queryKeys.equipmentCategories,
    queryFn: ({ signal }) => apiRequest<EquipmentCategory[]>(CATEGORIES, { signal }),
    staleTime: 10 * 60_000,
  })
}

/** Equipment items, paged; `sort` is one of name, sku, createdAt, totalQuantity, dailyRate (`:asc` or `:desc`). */
export function useEquipmentList(params: EquipmentParams = {}) {
  return useQuery({
    queryKey: queryKeys.equipment.list(params),
    queryFn: ({ signal }) => apiRequest<EquipmentSummaryPage>(`${EQUIPMENT}${toQuery({ ...params })}`, { signal }),
  })
}

/** One item with its unit counts (serialized items) and `capacity`: what can be allocated. */
export function useEquipment(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.equipment.detail(id ?? ''),
    queryFn: ({ signal }) => apiRequest<Equipment>(`${EQUIPMENT}/${id ?? ''}`, { signal }),
    enabled: Boolean(id),
  })
}

export function useEquipmentUnits(id: string | undefined) {
  return useQuery({
    queryKey: queryKeys.equipment.units(id ?? ''),
    queryFn: ({ signal }) => apiRequest<EquipmentUnit[]>(`${EQUIPMENT}/${id ?? ''}/units`, { signal }),
    enabled: Boolean(id),
  })
}

/**
 * Exact availability of one item in a window: capacity, the peak of confirmed and live held allocations, what is
 * left, and the demand segments. `detailed` is false for callers without `allocations.read_any`: the allocations
 * then carry no allocation or event ids and no event titles.
 */
export function useEquipmentAvailability(
  id: string | undefined,
  from: string | undefined,
  to: string | undefined,
  qty = 1,
) {
  return useQuery({
    queryKey: queryKeys.equipment.availability(id ?? '', from ?? '', to ?? '', qty),
    queryFn: ({ signal }) =>
      apiRequest<EquipmentAvailability>(`${EQUIPMENT}/${id ?? ''}/availability${toQuery({ from, to, qty })}`, {
        signal,
      }),
    enabled: Boolean(id && from && to),
  })
}

/** Checks several items at once (`fits` is true when every item fits). Waits until a window and items are given. */
export function useBatchAvailability(from: string | undefined, to: string | undefined, items: AvailabilityItem[]) {
  return useQuery({
    queryKey: queryKeys.equipment.batchAvailability(from ?? '', to ?? '', items),
    queryFn: ({ signal }) =>
      apiRequest<BatchAvailability>(
        `${EQUIPMENT}/availability${toQuery({ from, to, items: availabilityItems(items) })}`,
        {
          signal,
        },
      ),
    enabled: Boolean(from && to && items.length > 0),
  })
}

// ---- Catalogue mutations (equipment.manage) -------------------------------------------------------------------

function useCategoryMutation<TVariables, TResult>(mutationFn: (variables: TVariables) => Promise<TResult>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.equipmentCategories }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.listAll }),
      ]),
  })
}

/** Errors to expect: `duplicate-name`. */
export function useCreateEquipmentCategory() {
  return useCategoryMutation((input: EquipmentCategoryInput) =>
    apiRequest<EquipmentCategory>(CATEGORIES, { method: 'POST', body: input }),
  )
}

export function useUpdateEquipmentCategory() {
  return useCategoryMutation(({ id, input }: { id: string; input: EquipmentCategoryInput }) =>
    apiRequest<EquipmentCategory>(`${CATEGORIES}/${id}`, { method: 'PUT', body: input }),
  )
}

/** Errors to expect: `category-in-use` while items use the category. */
export function useDeleteEquipmentCategory() {
  return useCategoryMutation(({ id }: { id: string }) =>
    apiRequest<undefined>(`${CATEGORIES}/${id}`, { method: 'DELETE' }),
  )
}

function refreshEquipment(queryClient: QueryClient, equipment: Equipment) {
  queryClient.setQueryData(queryKeys.equipment.detail(equipment.id), equipment)
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.equipment.listAll }),
    queryClient.invalidateQueries({ queryKey: queryKeys.equipment.units(equipment.id) }),
    queryClient.invalidateQueries({ queryKey: queryKeys.equipment.availabilityAll }),
    queryClient.invalidateQueries({ queryKey: queryKeys.shortagesAll }),
  ])
}

/**
 * Creates an item; leave `sku` empty to get a suggested one. `initialQuantity` is the starting stock of a
 * non-serialized item (a serialized item's stock is its units). Errors: `duplicate-sku`, `currency-not-allowed`.
 */
export function useCreateEquipment() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (input: EquipmentInput) => apiRequest<Equipment>(EQUIPMENT, { method: 'POST', body: input }),
    onSuccess: (created) => refreshEquipment(queryClient, created),
  })
}

export interface UpdateEquipmentVariables {
  id: string
  /** `version` as last read (If-Match is required): a stale version fails with 412. */
  version: string
  /** `isSerialized` cannot change (422) and `initialQuantity` must be left out: stock changes through adjustments. */
  input: EquipmentInput
}

export function useUpdateEquipment() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version, input }: UpdateEquipmentVariables) =>
      apiRequest<Equipment>(`${EQUIPMENT}/${id}`, { method: 'PUT', body: input, headers: ifMatch(version) }),
    onSuccess: (updated) => refreshEquipment(queryClient, updated),
  })
}

/** Soft-deletes an item. Errors: `equipment-in-use` while a confirmed allocation or a live hold ends in the future. */
export function useDeleteEquipment() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version?: string }) =>
      apiRequest<undefined>(`${EQUIPMENT}/${id}`, {
        method: 'DELETE',
        headers: version ? ifMatch(version) : undefined,
      }),
    onSuccess: (_, { id }) => {
      queryClient.removeQueries({ queryKey: queryKeys.equipment.detail(id) })
      return queryClient.invalidateQueries({ queryKey: queryKeys.equipment.listAll })
    },
  })
}

/**
 * Adds `delta` (negative removes) to a non-serialized item's stock. A reduction that leaves allocations short is
 * allowed: the answer's `warnings` list the future shortage segments. Errors: `stock-below-zero`,
 * `equipment-serialized`.
 */
export function useAdjustStock() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, ...body }: StockAdjustmentRequest & { id: string }) =>
      apiRequest<StockAdjustment>(`${EQUIPMENT}/${id}/stock-adjustments`, { method: 'POST', body }),
    onSuccess: (result) => refreshEquipment(queryClient, result.equipment),
  })
}

function useUnitMutation<TVariables extends { equipmentId: string }, TResult>(
  mutationFn: (variables: TVariables) => Promise<TResult>,
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (_, { equipmentId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.units(equipmentId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.detail(equipmentId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.listAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.availabilityAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.shortagesAll }),
      ]),
  })
}

/** Adds a unit to a serialized item. Errors: `duplicate-serial-number`, `equipment-not-serialized`. */
export function useAddEquipmentUnit() {
  return useUnitMutation(({ equipmentId, input }: { equipmentId: string; input: EquipmentUnitInput }) =>
    apiRequest<EquipmentUnit>(`${EQUIPMENT}/${equipmentId}/units`, { method: 'POST', body: input }),
  )
}

/**
 * Renames a unit or changes its status by hand: Available ↔ Maintenance, either → Retired. InUse comes only from
 * movements. Errors: `invalid-unit-status`, `duplicate-serial-number`; 412 for a stale `version`.
 */
export function useUpdateEquipmentUnit() {
  return useUnitMutation(
    ({ id, input, version }: { equipmentId: string; id: string; input: EquipmentUnitUpdate; version?: string }) =>
      apiRequest<EquipmentUnit>(`/api/v1/equipment-units/${id}`, {
        method: 'PUT',
        body: input,
        headers: version ? ifMatch(version) : undefined,
      }),
  )
}

// ---- Allocations ----------------------------------------------------------------------------------------------

/** An event's allocations (its organizer, `events.read_any` or `allocations.read_any`), newest first. */
export function useEventAllocations(eventId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.allocations.forEvent(eventId ?? ''),
    queryFn: ({ signal }) => apiRequest<Allocation[]>(`/api/v1/events/${eventId ?? ''}/allocations`, { signal }),
    enabled: Boolean(eventId),
  })
}

/** The allocation calendar (`allocations.read_any`) with event, organizer and item names. */
export function useAllocations(params: AllocationsParams = {}) {
  return useQuery({
    queryKey: queryKeys.allocations.list(params),
    queryFn: ({ signal }) => apiRequest<AllocationCalendarPage>(`${ALLOCATIONS}${toQuery({ ...params })}`, { signal }),
  })
}

function refreshAllocations(queryClient: QueryClient, eventIds: string[]) {
  return Promise.all([
    ...[...new Set(eventIds)].map((eventId) =>
      queryClient.invalidateQueries({ queryKey: queryKeys.allocations.forEvent(eventId) }),
    ),
    queryClient.invalidateQueries({ queryKey: queryKeys.allocations.all }),
    queryClient.invalidateQueries({ queryKey: queryKeys.equipment.availabilityAll }),
    queryClient.invalidateQueries({ queryKey: queryKeys.shortagesAll }),
  ])
}

export interface AllocateVariables {
  eventId: string
  items: AllocationItemInput[]
  from: string
  to: string
}

/**
 * Holds equipment for an event: all items or none. Every call carries its own Idempotency-Key (retries reuse it).
 * Errors to expect (`ApiError.is(...)`): `insufficient-stock` (the problem's `items` lists every item with
 * `requested`, `capacity`, `peakDemand`, `available` and `fits`), `equipment-inactive`, `event-not-reservable`,
 * `window-does-not-cover-event`, `window-outside-reservation`.
 */
export function useAllocateEquipment() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: AllocateVariables) =>
      apiRequest<AllocationSet>(`/api/v1/events/${variables.eventId}/allocations`, {
        method: 'POST',
        body: { items: variables.items, from: variables.from, to: variables.to },
        headers: idempotencyKeyFor(variables),
      }),
    onSuccess: (result, { eventId }) =>
      refreshAllocations(queryClient, [eventId, ...result.allocations.map((a) => a.eventId)]),
  })
}

function useAllocationMutation<TVariables>(mutationFn: (variables: TVariables) => Promise<Allocation>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: (allocation) => refreshAllocations(queryClient, [allocation.eventId]),
  })
}

/** Confirms a live hold (`allocations.confirm`). Errors: `hold-expired`, `invalid-state`. */
export function useConfirmAllocation() {
  return useAllocationMutation(({ id }: { id: string }) =>
    apiRequest<Allocation>(`${ALLOCATIONS}/${id}/confirm`, { method: 'POST' }),
  )
}

/**
 * Releases a held or confirmed allocation (the organizer or a resource manager). Errors: `equipment-outstanding`
 * while checked-out equipment has not come back, `invalid-state`.
 */
export function useReleaseAllocation() {
  return useAllocationMutation(({ id, reason }: { id: string; reason?: string }) =>
    apiRequest<Allocation>(`${ALLOCATIONS}/${id}/release`, { method: 'POST', body: { reason: reason ?? null } }),
  )
}

/** Moves a live hold's expiry later (`allocations.confirm`). Errors: `hold-extension-limit`, `hold-expired`, `invalid-state`. */
export function useExtendAllocationHold() {
  return useAllocationMutation(({ id, holdExpiresAt }: { id: string; holdExpiresAt: string }) =>
    apiRequest<Allocation>(`${ALLOCATIONS}/${id}/extend-hold`, { method: 'POST', body: { holdExpiresAt } }),
  )
}

// ---- Movements and shortages ----------------------------------------------------------------------------------

/** An allocation's movement ledger and summary (`movements.record` or `allocations.read_any`). */
export function useAllocationMovements(allocationId: string | undefined) {
  return useQuery({
    queryKey: queryKeys.allocations.movements(allocationId ?? ''),
    queryFn: ({ signal }) => apiRequest<MovementList>(`${ALLOCATIONS}/${allocationId ?? ''}/movements`, { signal }),
    enabled: Boolean(allocationId),
  })
}

export interface RecordMovementVariables extends MovementRequest {
  allocationId: string
  equipmentId: string
}

/**
 * Records CheckOut (confirmed allocations only), Return, Damaged or Lost (`movements.record`). Serialized items move
 * one unit at a time (`equipmentUnitId`, quantity 1). Errors: `movement-exceeds-allocation`, `unit-not-available`,
 * `unit-not-checked-out`, `invalid-state`.
 */
export function useRecordMovement() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ allocationId, type, quantity, equipmentUnitId, notes }: RecordMovementVariables) =>
      apiRequest<RecordedMovement>(`${ALLOCATIONS}/${allocationId}/movements`, {
        method: 'POST',
        body: { type, quantity, equipmentUnitId: equipmentUnitId ?? null, notes: notes ?? null },
      }),
    onSuccess: (_, { allocationId, equipmentId }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.allocations.movements(allocationId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.detail(equipmentId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.units(equipmentId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.equipment.availabilityAll }),
        queryClient.invalidateQueries({ queryKey: queryKeys.shortagesAll }),
      ]),
  })
}

/**
 * Items whose confirmed and live held allocations need more than their capacity somewhere in the window (at most
 * 92 days), with the short segments and the allocations in them (`allocations.read_any`).
 */
export function useShortages(from: string | undefined, to: string | undefined) {
  return useQuery({
    queryKey: queryKeys.shortages(from ?? '', to ?? ''),
    queryFn: ({ signal }) =>
      apiRequest<ShortageReport>(`/api/v1/resources/shortages${toQuery({ from, to })}`, { signal }),
    enabled: Boolean(from && to),
  })
}
