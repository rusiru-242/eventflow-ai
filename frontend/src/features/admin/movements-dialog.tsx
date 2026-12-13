import { useState } from 'react'
import { toast } from 'sonner'
import { FormAlert, FormField } from '@/components/form-field'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { SelectField } from '@/features/admin/ui'
import { usePermission } from '@/features/auth/session'
import { useAllocationMovements, useEquipment, useEquipmentUnits, useRecordMovement } from '@/features/resources/api'
import type { MovementType } from '@/lib/api/types'
import { formatDateTime } from '@/lib/dates'
import { describeError } from '@/lib/errors'

const LABELS: Record<MovementType, string> = {
  CheckOut: 'Check out',
  Return: 'Return',
  Damaged: 'Damaged',
  Lost: 'Lost',
}

/** The check-out / return / damaged / lost ledger of one allocation, with its running totals. */
export function MovementsDialog({
  allocation,
  onClose,
}: {
  allocation: { id: string; equipmentId: string; equipmentName: string; eventTitle: string; status: string }
  onClose: () => void
}) {
  const canRecord = usePermission('movements.record')
  const movements = useAllocationMovements(allocation.id)
  const equipment = useEquipment(allocation.equipmentId)

  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Movements: {allocation.equipmentName}</DialogTitle>
          <DialogDescription>{allocation.eventTitle}</DialogDescription>
        </DialogHeader>
        {movements.isPending || equipment.isPending ? (
          <LoadingState label="Loading movements…" />
        ) : movements.isError || equipment.isError ? (
          <ErrorState
            error={movements.error ?? equipment.error}
            onRetry={() => {
              void movements.refetch()
              void equipment.refetch()
            }}
          />
        ) : (
          <>
            <dl className="grid grid-cols-3 gap-2 text-sm sm:grid-cols-6" aria-label="Movement totals">
              {(
                [
                  ['Allocated', movements.data.summary.allocated],
                  ['Checked out', movements.data.summary.checkedOut],
                  ['Returned', movements.data.summary.returned],
                  ['Damaged', movements.data.summary.damaged],
                  ['Lost', movements.data.summary.lost],
                  ['Outstanding', movements.data.summary.outstanding],
                ] as const
              ).map(([term, value]) => (
                <div key={term} className="rounded-md border p-2">
                  <dt className="text-xs text-muted-foreground">{term}</dt>
                  <dd className="text-lg font-semibold">{value}</dd>
                </div>
              ))}
            </dl>
            {canRecord && allocation.status === 'Confirmed' ? (
              <RecordForm
                allocationId={allocation.id}
                equipmentId={allocation.equipmentId}
                serialized={equipment.data.isSerialized}
              />
            ) : (
              <p className="text-sm text-muted-foreground">
                Movements can be recorded on confirmed allocations by resource staff.
              </p>
            )}
            {movements.data.movements.length === 0 ? (
              <EmptyState title="No movements yet" />
            ) : (
              <ul className="divide-y rounded-xl border text-sm" aria-label="Movement history">
                {movements.data.movements.map((m) => (
                  <li key={m.id} className="px-3 py-2">
                    <span className="font-medium">{LABELS[m.type]}</span> × {m.quantity}
                    {m.serialNumber ? ` · ${m.serialNumber}` : ''} ·{' '}
                    <span className="text-muted-foreground">{formatDateTime(m.occurredAt, 'UTC')} UTC</span>
                    {m.notes ? <span className="block">{m.notes}</span> : null}
                  </li>
                ))}
              </ul>
            )}
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}

function RecordForm({
  allocationId,
  equipmentId,
  serialized,
}: {
  allocationId: string
  equipmentId: string
  serialized: boolean
}) {
  const record = useRecordMovement()
  const units = useEquipmentUnits(serialized ? equipmentId : undefined)
  const [type, setType] = useState<MovementType>('CheckOut')
  const [quantity, setQuantity] = useState('1')
  const [unitId, setUnitId] = useState('')
  const [notes, setNotes] = useState('')
  const [error, setError] = useState<string>()
  // Check-out takes an available unit; the other movements act on a unit that is out.
  const wanted = type === 'CheckOut' ? 'Available' : 'InUse'
  const choices = units.data?.filter((u) => u.status === wanted) ?? []

  const save = async () => {
    if (serialized ? !unitId : !/^[1-9]\d*$/.test(quantity)) {
      setError(serialized ? 'Choose a unit.' : 'Enter a quantity of at least 1.')
      return
    }
    setError(undefined)
    try {
      await record.mutateAsync({
        allocationId,
        equipmentId,
        type,
        quantity: serialized ? 1 : Number(quantity),
        ...(serialized ? { equipmentUnitId: unitId } : {}),
        ...(notes.trim() ? { notes: notes.trim() } : {}),
      })
      toast.success(`${LABELS[type]} recorded`)
      setUnitId('')
      setNotes('')
    } catch (failure) {
      const { title, detail } = describeError(failure)
      setError(detail ?? title)
    }
  }

  return (
    <form
      noValidate
      className="grid gap-3 rounded-xl border p-3 sm:grid-cols-2"
      onSubmit={(e) => {
        e.preventDefault()
        void save()
      }}
    >
      <SelectField
        label="Movement"
        value={type}
        onChange={(e) => {
          setType(e.target.value as MovementType)
          setUnitId('')
        }}
      >
        {Object.entries(LABELS).map(([value, label]) => (
          <option key={value} value={value}>
            {label}
          </option>
        ))}
      </SelectField>
      {serialized ? (
        <SelectField
          label="Unit"
          value={unitId}
          onChange={(e) => {
            setUnitId(e.target.value)
          }}
        >
          <option value="">Choose a unit</option>
          {choices.map((u) => (
            <option key={u.id} value={u.id}>
              {u.serialNumber}
            </option>
          ))}
        </SelectField>
      ) : (
        <FormField
          id="movement-quantity"
          label="Quantity"
          inputMode="numeric"
          value={quantity}
          onChange={(e) => {
            setQuantity(e.target.value)
          }}
        />
      )}
      <FormField
        id="movement-notes"
        label="Notes (optional)"
        className="sm:col-span-2"
        value={notes}
        maxLength={1000}
        onChange={(e) => {
          setNotes(e.target.value)
        }}
      />
      <div className="sm:col-span-2">
        <FormAlert message={error} />
        <Button type="submit" className="mt-2" disabled={record.isPending}>
          Record movement
        </Button>
      </div>
    </form>
  )
}
