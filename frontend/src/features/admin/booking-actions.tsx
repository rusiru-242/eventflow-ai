import { useState } from 'react'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { FormField } from '@/components/form-field'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { utcToZonedLocal, zonedLocalToUtc } from '@/lib/dates'

/** Confirm / Extend hold / Release for one booking (venue reservation or equipment allocation). */
export function BookingActions({
  status,
  name,
  holdExpiresAt,
  timeZone,
  canConfirm,
  busy,
  onConfirm,
  onExtend,
  onRelease,
}: {
  status: string
  /** What is booked, for accessible button names. */
  name: string
  holdExpiresAt?: string | null | undefined
  timeZone: string
  canConfirm: boolean
  busy: boolean
  onConfirm: () => void
  onExtend: (holdExpiresAt: string) => void
  onRelease: () => void
}) {
  const [extending, setExtending] = useState(false)
  if (status !== 'Held' && status !== 'Confirmed') return null
  const held = status === 'Held'

  return (
    <div className="flex flex-wrap gap-2">
      {held && canConfirm ? (
        <>
          <Button size="sm" disabled={busy} aria-label={`Confirm ${name}`} onClick={onConfirm}>
            Confirm
          </Button>
          <Button
            size="sm"
            variant="outline"
            disabled={busy}
            aria-label={`Extend hold on ${name}`}
            onClick={() => {
              setExtending(true)
            }}
          >
            Extend
          </Button>
        </>
      ) : null}
      {canConfirm ? (
        <ConfirmDialog
          title="Release this booking?"
          description={`${name} becomes available to others. The organizer is notified.`}
          confirmLabel="Release"
          destructive
          onConfirm={onRelease}
          trigger={
            <Button size="sm" variant="outline" disabled={busy} aria-label={`Release ${name}`}>
              Release
            </Button>
          }
        />
      ) : null}
      {extending ? (
        <ExtendDialog
          current={holdExpiresAt ?? new Date().toISOString()}
          timeZone={timeZone}
          onClose={() => {
            setExtending(false)
          }}
          onExtend={(value) => {
            setExtending(false)
            onExtend(value)
          }}
        />
      ) : null}
    </div>
  )
}

function ExtendDialog({
  current,
  timeZone,
  onClose,
  onExtend,
}: {
  current: string
  timeZone: string
  onClose: () => void
  onExtend: (value: string) => void
}) {
  const [value, setValue] = useState(() => utcToZonedLocal(current, timeZone))
  const [error, setError] = useState<string>()
  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) onClose()
      }}
    >
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Extend the hold</DialogTitle>
          <DialogDescription>Choose when the hold should expire instead ({timeZone}).</DialogDescription>
        </DialogHeader>
        <FormField
          id="hold-expiry"
          label="New expiry"
          type="datetime-local"
          value={value}
          error={error}
          onChange={(e) => {
            setValue(e.target.value)
          }}
        />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            Cancel
          </Button>
          <Button
            onClick={() => {
              const utc = zonedLocalToUtc(value, timeZone)
              if (!utc || Date.parse(utc) <= Date.parse(current)) {
                setError('Choose a time after the current expiry.')
                return
              }
              onExtend(utc)
            }}
          >
            Extend hold
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
