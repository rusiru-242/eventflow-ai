import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { useNavigate, useParams } from 'react-router-dom'
import { toast } from 'sonner'
import { z } from 'zod'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { FormAlert, FormField, TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { useUsers } from '@/features/admin/api'
import { SelectField } from '@/features/admin/ui'
import { applyApiError } from '@/features/auth/form-errors'
import { usePermission } from '@/features/auth/session'
import { runMutation } from '@/features/organizer/feedback'
import {
  useAssignVenueManager,
  useCreateVenue,
  useCreateVenueBlock,
  useDeleteVenueBlock,
  useUpdateVenue,
  useVenue,
  useVenueBlocks,
  useVenueFeatures,
} from '@/features/venues/api'
import type { Venue } from '@/lib/api/types'
import { formatDateTime, zonedLocalToUtc } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'

const DEFAULT_ZONE = 'Asia/Colombo'

const money = z.string().regex(/^\d+(\.\d{1,2})?$/, 'Enter an amount such as 1500 or 1500.50.')

function isTimeZone(zone: string): boolean {
  try {
    new Intl.DateTimeFormat('en', { timeZone: zone })
    return true
  } catch {
    return false
  }
}

const schema = z.object({
  name: z.string().trim().min(1, 'Enter a name.').max(200),
  description: z.string().max(4000),
  addressLine1: z.string().trim().min(1, 'Enter the address.').max(200),
  city: z.string().trim().min(1, 'Enter the city.').max(100),
  country: z.string().trim().min(2, 'Enter the country.').max(100),
  capacity: z.string().regex(/^[1-9]\d*$/, 'Enter a whole number above 0.'),
  hourlyRate: money,
  dailyRate: z.union([z.literal(''), money]),
  timeZone: z.string().refine(isTimeZone, 'Enter an IANA time zone such as Asia/Colombo.'),
  isActive: z.boolean(),
  featureIds: z.array(z.string()),
})
type Values = z.infer<typeof schema>

const FIELDS = [
  'name',
  'description',
  'addressLine1',
  'city',
  'country',
  'capacity',
  'hourlyRate',
  'dailyRate',
  'timeZone',
] as const

/** /admin/venues/new and /admin/venues/:id. */
export function VenuePage() {
  const { id } = useParams()
  const venue = useVenue(id)
  usePageMeta({ title: id ? (venue.data?.name ?? 'Venue') : 'New venue' })

  if (!id) {
    return (
      <>
        <PageHeader title="New venue" description="Prices are in Sri Lankan rupees." />
        <VenueForm />
      </>
    )
  }
  if (venue.isPending) return <LoadingState label="Loading the venue…" rows={5} />
  if (venue.isError) {
    return (
      <>
        <PageHeader title="Venue" />
        <ErrorState error={venue.error} onRetry={() => void venue.refetch()} />
      </>
    )
  }
  const v = venue.data
  return (
    <>
      <PageHeader
        title={v.name}
        description={v.canManage ? `${v.city}, ${v.country}` : 'You can view this venue but not change it.'}
      />
      {v.canManage ? (
        <>
          <VenueForm key={v.version} venue={v} />
          <ManagerAssignment venue={v} />
          <Blocks venue={v} />
        </>
      ) : (
        <EmptyState title="Read only" description="Only this venue's manager or an administrator can change it." />
      )}
    </>
  )
}

function VenueForm({ venue }: { venue?: Venue }) {
  const navigate = useNavigate()
  const create = useCreateVenue()
  const update = useUpdateVenue()
  const features = useVenueFeatures()
  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: venue?.name ?? '',
      description: venue?.description ?? '',
      addressLine1: venue?.addressLine1 ?? '',
      city: venue?.city ?? '',
      country: venue?.country ?? 'Sri Lanka',
      capacity: venue ? String(venue.capacity) : '',
      hourlyRate: venue?.hourlyRate ?? '',
      dailyRate: venue?.dailyRate ?? '',
      timeZone: venue?.timeZone ?? DEFAULT_ZONE,
      isActive: venue?.isActive ?? true,
      featureIds: venue?.features.map((f) => f.id) ?? [],
    },
  })
  const errors = form.formState.errors
  const [featureIds, isActive] = useWatch({ control: form.control, name: ['featureIds', 'isActive'] })

  const submit = form.handleSubmit(async (values) => {
    const input = {
      name: values.name,
      description: values.description.trim() || null,
      addressLine1: values.addressLine1,
      addressLine2: venue?.addressLine2 ?? null,
      city: values.city,
      region: venue?.region ?? null,
      postalCode: venue?.postalCode ?? null,
      country: values.country,
      capacity: Number(values.capacity),
      hourlyRate: values.hourlyRate,
      dailyRate: values.dailyRate || null,
      currency: venue?.currency ?? 'LKR',
      timeZone: values.timeZone,
      isActive: values.isActive,
      features: values.featureIds.map((featureId) => ({
        featureId,
        notes: venue?.features.find((f) => f.id === featureId)?.notes ?? null,
      })),
    }
    try {
      if (venue) {
        await update.mutateAsync({ id: venue.id, version: venue.version, input })
        toast.success('Venue saved')
      } else {
        const created = await create.mutateAsync(input)
        toast.success('Venue created')
        await navigate(`/admin/venues/${created.id}`)
      }
    } catch (error) {
      applyApiError(error, form.setError, [...FIELDS])
    }
  })

  const field = (name: (typeof FIELDS)[number], label: string, description?: string) => (
    <FormField
      id={`venue-${name}`}
      label={label}
      description={description}
      {...form.register(name)}
      error={errors[name]?.message}
    />
  )

  return (
    <form noValidate className="flex flex-col gap-4 rounded-xl border bg-card p-5" onSubmit={(e) => void submit(e)}>
      <FormAlert message={errors.root?.message} />
      <div className="grid gap-4 sm:grid-cols-2">
        {field('name', 'Name')}
        {field('addressLine1', 'Address')}
        {field('city', 'City')}
        {field('country', 'Country')}
        {field('capacity', 'Capacity')}
        {field('timeZone', 'Time zone')}
        {field('hourlyRate', `Price per hour (${venue?.currency ?? 'LKR'})`)}
        {field('dailyRate', `Price per day (${venue?.currency ?? 'LKR'}, optional)`)}
      </div>
      <TextareaField
        id="venue-description"
        label="Description"
        {...form.register('description')}
        error={errors.description?.message}
      />
      <fieldset>
        <legend className="mb-2 text-sm font-medium">Features</legend>
        <div className="flex flex-wrap gap-4">
          {features.data?.map((feature) => (
            <div key={feature.id} className="flex items-center gap-2">
              <Checkbox
                id={`feature-${feature.id}`}
                checked={featureIds.includes(feature.id)}
                onCheckedChange={(on) => {
                  const current = form.getValues('featureIds')
                  form.setValue(
                    'featureIds',
                    on === true ? [...current, feature.id] : current.filter((f) => f !== feature.id),
                    { shouldDirty: true },
                  )
                }}
              />
              <Label htmlFor={`feature-${feature.id}`} className="font-normal">
                {feature.name}
              </Label>
            </div>
          ))}
        </div>
      </fieldset>
      <div className="flex items-center gap-2">
        <Checkbox
          id="venue-active"
          checked={isActive}
          onCheckedChange={(on) => {
            form.setValue('isActive', on === true, { shouldDirty: true })
          }}
        />
        <Label htmlFor="venue-active" className="font-normal">
          Active (can be booked)
        </Label>
      </div>
      <div>
        <Button type="submit" disabled={create.isPending || update.isPending}>
          {create.isPending || update.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          {venue ? 'Save venue' : 'Create venue'}
        </Button>
      </div>
    </form>
  )
}

function ManagerAssignment({ venue }: { venue: Venue }) {
  const allowed = usePermission('users.manage')
  const managers = useUsers({ role: 'VenueManager', pageSize: 100 }, allowed)
  const assign = useAssignVenueManager()
  if (!allowed) return null
  return (
    <Section title="Manager" description="A venue manager sees and changes only the venues assigned to them.">
      <SelectField
        label="Venue manager"
        className="max-w-sm"
        value={venue.managerId ?? ''}
        disabled={assign.isPending || managers.isPending}
        onChange={(e) =>
          void runMutation(
            assign.mutateAsync({ id: venue.id, managerId: e.target.value || null, version: venue.version }),
            'Manager updated',
          )
        }
      >
        <option value="">No manager</option>
        {managers.data?.items.map((user) => (
          <option key={user.id} value={user.id}>
            {user.firstName} {user.lastName} ({user.email})
          </option>
        ))}
      </SelectField>
    </Section>
  )
}

function Blocks({ venue }: { venue: Venue }) {
  const blocks = useVenueBlocks(venue.id)
  const create = useCreateVenueBlock()
  const remove = useDeleteVenueBlock()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string>()

  const add = async () => {
    const start = zonedLocalToUtc(from, venue.timeZone)
    const end = zonedLocalToUtc(to, venue.timeZone)
    if (!start || !end || end <= start || !reason.trim()) {
      setError('Give a start, a later end and a reason.')
      return
    }
    setError(undefined)
    const added = await runMutation(
      create.mutateAsync({ venueId: venue.id, input: { from: start, to: end, reason: reason.trim() } }),
      'Block added',
    )
    if (added) {
      setFrom('')
      setTo('')
      setReason('')
    }
  }

  return (
    <Section title="Blocks" description={`Times the venue cannot be booked (${venue.timeZone}).`}>
      <form
        noValidate
        className="grid gap-3 rounded-xl border bg-card p-4 sm:grid-cols-[1fr_1fr_2fr_auto] sm:items-end"
        onSubmit={(e) => {
          e.preventDefault()
          void add()
        }}
      >
        <FormField
          id="block-from"
          label="From"
          type="datetime-local"
          value={from}
          onChange={(e) => {
            setFrom(e.target.value)
          }}
        />
        <FormField
          id="block-to"
          label="To"
          type="datetime-local"
          value={to}
          onChange={(e) => {
            setTo(e.target.value)
          }}
        />
        <FormField
          id="block-reason"
          label="Reason"
          value={reason}
          maxLength={500}
          onChange={(e) => {
            setReason(e.target.value)
          }}
        />
        <Button type="submit" disabled={create.isPending}>
          Add block
        </Button>
      </form>
      <FormAlert message={error} />
      {blocks.isPending ? (
        <LoadingState label="Loading blocks…" />
      ) : blocks.isError ? (
        <ErrorState error={blocks.error} onRetry={() => void blocks.refetch()} />
      ) : blocks.data.length === 0 ? (
        <EmptyState title="No blocks" />
      ) : (
        <ul className="divide-y rounded-xl border bg-card text-sm">
          {blocks.data.map((block) => (
            <li key={block.id} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
              <span>
                <span className="font-medium">{block.reason}</span> · {formatDateTime(block.from, venue.timeZone)} –{' '}
                {formatDateTime(block.to, venue.timeZone)}
              </span>
              <ConfirmDialog
                title="Remove this block?"
                description="The time becomes bookable again."
                confirmLabel="Remove"
                destructive
                onConfirm={() =>
                  void runMutation(remove.mutateAsync({ venueId: venue.id, blockId: block.id }), 'Block removed')
                }
                trigger={
                  <Button size="sm" variant="outline" aria-label={`Remove block ${block.reason}`}>
                    Remove
                  </Button>
                }
              />
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}
