import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Facts } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import {
  useAddEquipmentUnit,
  useAdjustStock,
  useEquipment,
  useEquipmentUnits,
  useUpdateEquipment,
  useUpdateEquipmentUnit,
} from '@/features/resources/api'
import type { Equipment, ShortageWarning } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

/** /admin/resources/:id: one item, its stock adjustments or serialized units. */
export function EquipmentPage() {
  const { id = '' } = useParams()
  const equipment = useEquipment(id)
  const manages = usePermission('equipment.manage')
  usePageMeta({ title: equipment.data?.name ?? 'Equipment' })

  if (equipment.isPending) return <LoadingState label="Loading the item…" rows={5} />
  if (equipment.isError) {
    return (
      <>
        <PageHeader title="Equipment" />
        <ErrorState error={equipment.error} onRetry={() => void equipment.refetch()} />
      </>
    )
  }
  const item = equipment.data
  return (
    <>
      <PageHeader
        title={item.name}
        description={`${item.sku} · ${item.categoryName}`}
        actions={manages ? <ActiveToggle item={item} /> : null}
      />
      <Facts
        rows={[
          ['Kind', item.isSerialized ? 'Serialized units' : 'Bulk stock'],
          ['Total', item.totalQuantity],
          ['Usable', item.capacity],
          ['Daily rate', `${item.currency} ${item.dailyRate}`],
          ['State', item.isActive ? 'Active' : 'Inactive'],
        ]}
      />
      {item.isSerialized ? <Units item={item} manages={manages} /> : manages ? <Adjustment item={item} /> : null}
    </>
  )
}

function ActiveToggle({ item }: { item: Equipment }) {
  const update = useUpdateEquipment()
  return (
    <Button
      variant="outline"
      disabled={update.isPending}
      onClick={() =>
        void runMutation(
          update.mutateAsync({
            id: item.id,
            version: item.version,
            input: {
              categoryId: item.categoryId,
              name: item.name,
              sku: item.sku,
              description: item.description ?? null,
              unitOfMeasure: item.unitOfMeasure,
              dailyRate: item.dailyRate,
              currency: item.currency,
              isSerialized: item.isSerialized,
              isActive: !item.isActive,
            },
          }),
          item.isActive ? 'Item deactivated' : 'Item activated',
        )
      }
    >
      {item.isActive ? 'Deactivate' : 'Activate'}
    </Button>
  )
}

function Adjustment({ item }: { item: Equipment }) {
  const adjust = useAdjustStock()
  const [delta, setDelta] = useState('')
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string>()
  const [warnings, setWarnings] = useState<ShortageWarning[]>([])

  const save = async () => {
    const change = Number(delta)
    if (!/^[+-]?\d+$/.test(delta.trim()) || change === 0 || !reason.trim()) {
      setError('Enter a whole number other than zero (negative removes) and a reason.')
      return
    }
    setError(undefined)
    const result = await runMutation(
      adjust.mutateAsync({ id: item.id, delta: change, reason: reason.trim() }),
      'Stock adjusted',
    )
    if (result) {
      setWarnings(result.warnings)
      setDelta('')
      setReason('')
    }
  }

  return (
    <Section title="Adjust stock" description="Every adjustment is recorded with its reason.">
      {warnings.length > 0 ? (
        <div role="alert" className="rounded-md border bg-status-warning p-3 text-sm text-status-warning-foreground">
          <p className="font-medium">This leaves bookings short:</p>
          <ul className="list-disc pl-5">
            {warnings.map((w) => (
              <li key={w.from}>
                {formatDateTime(w.from, 'UTC')} – {formatDateTime(w.to, 'UTC')} UTC: {w.demand} needed, {w.capacity}{' '}
                usable ({w.shortfall} short)
              </li>
            ))}
          </ul>
        </div>
      ) : null}
      <form
        noValidate
        className="grid gap-3 rounded-xl border bg-card p-4 sm:grid-cols-[1fr_2fr_auto] sm:items-end"
        onSubmit={(e) => {
          e.preventDefault()
          void save()
        }}
      >
        <FormField
          id="stock-delta"
          label="Change"
          inputMode="numeric"
          value={delta}
          onChange={(e) => {
            setDelta(e.target.value)
          }}
        />
        <FormField
          id="stock-reason"
          label="Reason"
          value={reason}
          maxLength={500}
          onChange={(e) => {
            setReason(e.target.value)
          }}
        />
        <Button type="submit" disabled={adjust.isPending}>
          Adjust stock
        </Button>
      </form>
      <FormAlert message={error} />
    </Section>
  )
}

function Units({ item, manages }: { item: Equipment; manages: boolean }) {
  const units = useEquipmentUnits(item.id)
  const add = useAddEquipmentUnit()
  const update = useUpdateEquipmentUnit()
  const [serial, setSerial] = useState('')

  const setStatus = (
    unit: { id: string; serialNumber: string; version: string },
    status: 'Available' | 'Maintenance' | 'Retired',
  ) =>
    void runMutation(
      update.mutateAsync({
        equipmentId: item.id,
        id: unit.id,
        version: unit.version,
        input: { serialNumber: unit.serialNumber, status },
      }),
      'Unit updated',
    )

  return (
    <Section title="Units">
      {manages ? (
        <form
          className="flex flex-wrap items-end gap-2"
          onSubmit={(e) => {
            e.preventDefault()
            if (!serial.trim()) return
            void runMutation(
              add.mutateAsync({ equipmentId: item.id, input: { serialNumber: serial.trim() } }),
              'Unit added',
            ).then((added) => {
              if (added) setSerial('')
            })
          }}
        >
          <FormField
            id="unit-serial"
            label="Serial number"
            value={serial}
            maxLength={100}
            onChange={(e) => {
              setSerial(e.target.value)
            }}
          />
          <Button type="submit" disabled={add.isPending || !serial.trim()}>
            Add unit
          </Button>
        </form>
      ) : null}
      {units.isPending ? (
        <LoadingState />
      ) : units.isError ? (
        <ErrorState error={units.error} onRetry={() => void units.refetch()} />
      ) : units.data.length === 0 ? (
        <EmptyState title="No units yet" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card text-sm">
          {units.data.map((unit) => (
            <li key={unit.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2">
              <span className="flex items-center gap-2">
                <span className="font-medium">{unit.serialNumber}</span>
                <StatusBadge domain="equipmentUnit" status={unit.status} />
              </span>
              {manages && (unit.status === 'Available' || unit.status === 'Maintenance') ? (
                <span className="flex gap-2">
                  <Button
                    size="sm"
                    variant="outline"
                    aria-label={`${unit.status === 'Available' ? 'Send to maintenance' : 'Make available'}: ${unit.serialNumber}`}
                    onClick={() => {
                      setStatus(unit, unit.status === 'Available' ? 'Maintenance' : 'Available')
                    }}
                  >
                    {unit.status === 'Available' ? 'Maintenance' : 'Make available'}
                  </Button>
                  <Button
                    size="sm"
                    variant="ghost"
                    aria-label={`Retire ${unit.serialNumber}`}
                    onClick={() => {
                      setStatus(unit, 'Retired')
                    }}
                  >
                    Retire
                  </Button>
                </span>
              ) : null}
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}
