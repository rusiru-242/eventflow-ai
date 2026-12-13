import { useMemo } from 'react'
import type { UseFormReturn } from 'react-hook-form'
import { FormField, TextareaField } from '@/components/form-field'
import { Label } from '@/components/ui/label'
import { useEventCategories } from '@/features/events/api'
import { selectClass } from '@/features/organizer/ui'
import { timeZoneOptions, type EventDetailsValues } from '@/features/organizer/schemas'
import { cn } from '@/lib/utils'

type Form = UseFormReturn<EventDetailsValues>

function SelectField({
  id,
  label,
  error,
  children,
  ...props
}: React.ComponentProps<'select'> & { id: string; label: string; error?: string | undefined }) {
  return (
    <div className="flex flex-col gap-2">
      <Label htmlFor={id}>{label}</Label>
      <select
        id={id}
        className={cn(selectClass, 'w-full aria-invalid:border-destructive')}
        {...(error ? { 'aria-invalid': true, 'aria-describedby': `${id}-error` } : {})}
        {...props}
      >
        {children}
      </select>
      {error ? (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      ) : null}
    </div>
  )
}

export function BasicsFields({ form }: { form: Form }) {
  const categories = useEventCategories()
  const { register, formState } = form
  return (
    <div className="flex flex-col gap-4">
      <FormField id="event-title" label="Title" error={formState.errors.title?.message} {...register('title')} />
      {/* Remounted when the options arrive, so the form's current category is selected in the new list. */}
      <SelectField
        key={categories.data ? 'loaded' : 'loading'}
        id="event-category"
        label="Category"
        error={
          formState.errors.categoryId?.message ?? (categories.isError ? 'Categories could not be loaded.' : undefined)
        }
        {...register('categoryId')}
      >
        <option value="">{categories.isPending ? 'Loading categories…' : 'Choose a category'}</option>
        {(categories.data ?? []).map((category) => (
          <option key={category.id} value={category.id}>
            {category.name}
          </option>
        ))}
      </SelectField>
      <TextareaField
        id="event-description"
        label="Description"
        description="Shown on the public page once the event is published."
        rows={5}
        error={formState.errors.description?.message}
        {...register('description')}
      />
    </div>
  )
}

export function WhenFields({ form }: { form: Form }) {
  const { register, formState, watch } = form
  const timeZone = watch('timeZone')
  const zones = useMemo(() => timeZoneOptions(timeZone), [timeZone])
  return (
    <div className="flex flex-col gap-4">
      <SelectField
        id="event-time-zone"
        label="Time zone"
        error={formState.errors.timeZone?.message}
        {...register('timeZone')}
      >
        {zones.map((zone) => (
          <option key={zone} value={zone}>
            {zone}
          </option>
        ))}
      </SelectField>
      <div className="grid gap-4 sm:grid-cols-2">
        <FormField
          id="event-starts"
          type="datetime-local"
          label="Starts"
          description={`Local time in ${timeZone}.`}
          error={formState.errors.startsLocal?.message}
          {...register('startsLocal')}
        />
        <FormField
          id="event-ends"
          type="datetime-local"
          label="Ends"
          description={`Local time in ${timeZone}.`}
          error={formState.errors.endsLocal?.message}
          {...register('endsLocal')}
        />
      </div>
      <p className="text-sm text-muted-foreground">
        You can leave the dates empty for now; they are needed before you book a venue or submit for approval.
      </p>
    </div>
  )
}

export function AudienceFields({ form }: { form: Form }) {
  const { register, formState } = form
  return (
    <div className="flex flex-col gap-4">
      <FormField
        id="event-attendance"
        type="number"
        min={0}
        inputMode="numeric"
        label="Expected attendance"
        description="Venues smaller than this are not offered."
        error={formState.errors.expectedAttendance?.message}
        {...register('expectedAttendance', { valueAsNumber: true })}
      />
      <fieldset className="flex flex-col gap-2">
        <legend className="mb-2 text-sm font-medium">Visibility</legend>
        {(
          [
            ['Public', 'Public', 'Listed on the public site once published.'],
            ['Private', 'Private', 'Only people with the link can find it.'],
          ] as const
        ).map(([value, label, hint]) => (
          <label
            key={value}
            className="flex items-start gap-3 rounded-lg border p-3 text-sm has-checked:border-primary"
          >
            <input type="radio" value={value} className="mt-1 accent-primary" {...register('visibility')} />
            <span className="flex flex-col">
              <span className="font-medium">{label}</span>
              <span className="text-muted-foreground">{hint}</span>
            </span>
          </label>
        ))}
      </fieldset>
    </div>
  )
}
