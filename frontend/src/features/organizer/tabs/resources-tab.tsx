import { CalendarX, Loader2, Package, Search } from 'lucide-react'
import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import {
  useAllocateEquipment,
  useBatchAvailability,
  useEquipmentList,
  useEventAllocations,
  useReleaseAllocation,
} from '@/features/resources/api'
import type { AvailabilityItem } from '@/lib/api/query-keys'
import { formatMoney, relativeTime } from '@/lib/dates'

const ACTIVE = new Set(['Held', 'Confirmed'])
const PLANNING = new Set(['Draft', 'ChangesRequested', 'PlanningFailed', 'ProposalReady'])

export function ResourcesTab({ event, onReload }: TabProps) {
  const allocations = useEventAllocations(event.id)
  const release = useReleaseAllocation()
  const canBook = PLANNING.has(event.status)
  const active = (allocations.data ?? []).filter((a) => ACTIVE.has(a.status))

  return (
    <div className="flex flex-col gap-8">
      <Section title="Equipment for this event" description="Held items wait for the resource manager to confirm them.">
        {allocations.isPending ? (
          <LoadingState label="Loading equipment…" rows={2} />
        ) : allocations.isError ? (
          <ErrorState error={allocations.error} onRetry={() => void allocations.refetch()} />
        ) : active.length === 0 ? (
          <EmptyState
            icon={Package}
            title="No equipment yet"
            description={canBook ? 'Choose items below. Equipment is optional.' : 'This event has no equipment.'}
            className="rounded-xl border border-dashed"
          />
        ) : (
          <div className="overflow-x-auto rounded-xl border bg-card">
            <Table aria-label="Equipment for this event">
              <TableHeader>
                <TableRow>
                  <TableHead>Item</TableHead>
                  <TableHead className="text-right">Quantity</TableHead>
                  <TableHead>Status</TableHead>
                  <TableHead>Cost</TableHead>
                  <TableHead>
                    <span className="sr-only">Actions</span>
                  </TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {active.map((allocation) => (
                  <TableRow key={allocation.id}>
                    <TableCell>
                      <span className="flex flex-col">
                        <span className="font-medium">{allocation.equipmentName}</span>
                        <span className="text-xs text-muted-foreground">{allocation.sku}</span>
                      </span>
                    </TableCell>
                    <TableCell className="text-right tabular-nums">{allocation.quantity}</TableCell>
                    <TableCell>
                      <span className="flex flex-col gap-1">
                        <StatusBadge domain="booking" status={allocation.status} />
                        {allocation.status === 'Held' && allocation.holdExpiresAt ? (
                          <span className="text-xs text-muted-foreground">
                            Expires {relativeTime(allocation.holdExpiresAt)}
                          </span>
                        ) : null}
                      </span>
                    </TableCell>
                    <TableCell>{formatMoney(allocation.cost.amount, allocation.cost.currency)}</TableCell>
                    <TableCell className="text-right">
                      {canBook || event.status === 'Approved' ? (
                        <ConfirmDialog
                          trigger={
                            <Button variant="ghost" size="sm" disabled={release.isPending}>
                              Release<span className="sr-only"> {allocation.equipmentName}</span>
                            </Button>
                          }
                          title={`Release ${allocation.equipmentName}?`}
                          description="The items become available to other events."
                          confirmLabel="Release"
                          destructive
                          onConfirm={() => {
                            release.mutate(
                              { id: allocation.id },
                              {
                                onSuccess: () => toast.success('Equipment released.'),
                                onError: (error) => {
                                  toastMutationError(error, onReload)
                                },
                              },
                            )
                          }}
                        />
                      ) : null}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        )}
      </Section>
      {canBook ? <EquipmentPicker event={event} /> : null}
    </div>
  )
}

function EquipmentPicker({ event }: { event: TabProps['event'] }) {
  const [q, setQ] = useState('')
  const [quantities, setQuantities] = useState<Record<string, number>>({})
  const list = useEquipmentList({ active: true, pageSize: 50, ...(q.trim() ? { q: q.trim() } : {}) })
  const allocate = useAllocateEquipment()
  const items: AvailabilityItem[] = useMemo(
    () =>
      Object.entries(quantities)
        .filter(([, quantity]) => quantity > 0)
        .map(([equipmentId, quantity]) => ({ equipmentId, quantity })),
    [quantities],
  )
  const from = event.startsAt ?? undefined
  const to = event.endsAt ?? undefined
  const availability = useBatchAvailability(from, to, items)

  if (!from || !to) {
    return (
      <EmptyState
        icon={CalendarX}
        title="Add dates first"
        description="Equipment is checked and held for the event's start and end time."
        action={
          <Button asChild variant="outline" size="sm">
            <Link to={`/organizer/events/${event.id}`}>Edit details</Link>
          </Button>
        }
        className="rounded-xl border border-dashed"
      />
    )
  }

  const fit = (id: string) => availability.data?.items.find((item) => item.equipmentId === id)

  return (
    <Section title="Add equipment" description="Enter how many you need; availability is checked for the event's time.">
      <div className="flex max-w-sm flex-col gap-2">
        <Label htmlFor="equipment-search">Search</Label>
        <div className="relative">
          <Search className="absolute top-2.5 left-2.5 size-4 text-muted-foreground" aria-hidden="true" />
          <Input
            id="equipment-search"
            className="pl-8"
            placeholder="Name or SKU"
            value={q}
            onChange={(e) => {
              setQ(e.target.value)
            }}
          />
        </div>
      </div>
      {list.isPending ? (
        <LoadingState label="Loading equipment…" />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : list.data.items.length === 0 ? (
        <EmptyState icon={Package} title="No equipment found" className="rounded-xl border border-dashed" />
      ) : (
        <div className="overflow-x-auto rounded-xl border bg-card">
          <Table aria-label="Equipment catalogue">
            <TableHeader>
              <TableRow>
                <TableHead>Item</TableHead>
                <TableHead>Daily rate</TableHead>
                <TableHead>Quantity</TableHead>
                <TableHead>Availability</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {list.data.items.map((item) => {
                const check = fit(item.id)
                return (
                  <TableRow key={item.id}>
                    <TableCell>
                      <span className="flex flex-col">
                        <span className="font-medium">{item.name}</span>
                        <span className="text-xs text-muted-foreground">
                          {item.categoryName} · {item.sku}
                        </span>
                      </span>
                    </TableCell>
                    <TableCell>{formatMoney(item.dailyRate, item.currency)}</TableCell>
                    <TableCell>
                      <Input
                        type="number"
                        min={0}
                        max={item.capacity}
                        className="w-24"
                        aria-label={`Quantity of ${item.name}`}
                        value={quantities[item.id] ?? ''}
                        onChange={(e) => {
                          const value = Math.max(0, Math.floor(Number(e.target.value) || 0))
                          setQuantities((current) => ({ ...current, [item.id]: value }))
                        }}
                      />
                    </TableCell>
                    <TableCell className="text-sm">
                      {check ? (
                        check.fits ? (
                          <span className="text-status-success-foreground">{check.available} available</span>
                        ) : (
                          <span className="text-destructive">Only {check.available} available</span>
                        )
                      ) : (
                        <span className="text-muted-foreground">Up to {item.capacity}</span>
                      )}
                    </TableCell>
                  </TableRow>
                )
              })}
            </TableBody>
          </Table>
        </div>
      )}
      <div className="flex flex-wrap items-center gap-3">
        <Button
          disabled={
            items.length === 0 || allocate.isPending || availability.isFetching || availability.data?.fits === false
          }
          onClick={() => {
            allocate.mutate(
              { eventId: event.id, items, from, to },
              {
                onSuccess: (result) => {
                  setQuantities({})
                  toast.success(`Equipment held (${formatMoney(result.totalCost, result.currency)}).`)
                },
                onError: (error) => {
                  toastMutationError(error)
                },
              },
            )
          }}
        >
          {allocate.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Hold selected equipment
        </Button>
        {availability.data?.fits === false ? (
          <p role="status" className="text-sm text-destructive">
            Some items are not available in that quantity.
          </p>
        ) : null}
      </div>
    </Section>
  )
}
