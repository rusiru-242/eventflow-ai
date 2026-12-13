import { zodResolver } from '@hookform/resolvers/zod'
import { Check, ChevronLeft, ChevronRight, Loader2 } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { FormAlert } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Button } from '@/components/ui/button'
import { useCurrentUser } from '@/features/auth/session'
import { applyApiError } from '@/features/auth/form-errors'
import { useCreateEvent, useEventCategories } from '@/features/events/api'
import { AudienceFields, BasicsFields, WhenFields } from '@/features/organizer/event-fields'
import {
  EVENT_FIELDS,
  emptyEventValues,
  eventDetailsSchema,
  toEventInput,
  viewerTimeZone,
  type EventDetailsValues,
} from '@/features/organizer/schemas'
import { eventWhen } from '@/lib/dates'
import { usePageMeta } from '@/lib/seo'
import { cn } from '@/lib/utils'

const STEPS = [
  { title: 'Basics', fields: ['title', 'categoryId', 'description'] },
  { title: 'Date and time', fields: ['timeZone', 'startsLocal', 'endsLocal'] },
  { title: 'Audience', fields: ['expectedAttendance', 'visibility'] },
  { title: 'Review', fields: [] },
] as const satisfies readonly { title: string; fields: readonly (keyof EventDetailsValues)[] }[]

/** /organizer/events/new: a four-step wizard that creates a Draft event and opens it. */
export function NewEventPage() {
  usePageMeta({ title: 'New event' })
  const navigate = useNavigate()
  const me = useCurrentUser()
  const create = useCreateEvent()
  const [step, setStep] = useState(0)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const form = useForm<EventDetailsValues>({
    resolver: zodResolver(eventDetailsSchema),
    defaultValues: emptyEventValues(me.data?.timeZone ?? viewerTimeZone()),
    mode: 'onTouched',
  })
  const current = STEPS[step] ?? STEPS[0]
  const last = step === STEPS.length - 1

  // Move focus to the step heading so screen-reader and keyboard users land on the new step.
  const moved = useRef(false)
  useEffect(() => {
    if (moved.current) headingRef.current?.focus()
    moved.current = true
  }, [step])

  const next = async () => {
    if (await form.trigger([...current.fields])) setStep((s) => Math.min(s + 1, STEPS.length - 1))
  }

  const submit = form.handleSubmit(async (values) => {
    try {
      const created = await create.mutateAsync(toEventInput(values))
      toast.success('Event created as a draft.')
      void navigate(`/organizer/events/${created.id}`)
    } catch (error) {
      applyApiError(error, form.setError, EVENT_FIELDS)
      // Send the user back to the first step with a field error.
      const firstBad = STEPS.findIndex((s) => s.fields.some((f) => form.getFieldState(f).invalid))
      if (firstBad >= 0) setStep(firstBad)
    }
  })

  return (
    <>
      <PageHeader
        title="New event"
        description="Start with the essentials. You can change them until you submit for approval."
      />
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-[220px_minmax(0,1fr)]">
        <nav aria-label="Steps" className="min-w-0">
          <ol className="flex gap-2 overflow-x-auto lg:flex-col">
            {STEPS.map((s, index) => (
              <li key={s.title}>
                <span
                  aria-current={index === step ? 'step' : undefined}
                  className={cn(
                    'flex items-center gap-2 rounded-lg px-3 py-2 text-sm whitespace-nowrap',
                    index === step ? 'bg-accent font-medium text-accent-foreground' : 'text-muted-foreground',
                  )}
                >
                  <span
                    className={cn(
                      'flex size-6 items-center justify-center rounded-full border text-xs',
                      index < step && 'border-primary bg-primary text-primary-foreground',
                    )}
                  >
                    {index < step ? <Check className="size-3.5" aria-hidden="true" /> : index + 1}
                  </span>
                  {s.title}
                  {index < step ? <span className="sr-only">(done)</span> : null}
                </span>
              </li>
            ))}
          </ol>
        </nav>
        <form
          noValidate
          onSubmit={(event) => {
            event.preventDefault()
            if (last) void submit(event)
            else void next()
          }}
          className="flex min-w-0 flex-col gap-6 rounded-xl border bg-card p-5"
        >
          <h2 ref={headingRef} tabIndex={-1} className="text-lg font-semibold outline-none">
            Step {step + 1} of {STEPS.length}: {current.title}
          </h2>
          <FormAlert message={form.formState.errors.root?.message} />
          {step === 0 ? <BasicsFields form={form} /> : null}
          {step === 1 ? <WhenFields form={form} /> : null}
          {step === 2 ? <AudienceFields form={form} /> : null}
          {step === 3 ? <Review values={form.getValues()} /> : null}
          <div className="flex flex-wrap justify-between gap-2">
            <Button
              type="button"
              variant="outline"
              disabled={step === 0 || form.formState.isSubmitting}
              onClick={() => {
                setStep((s) => Math.max(s - 1, 0))
              }}
            >
              <ChevronLeft aria-hidden="true" />
              Back
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting}>
              {form.formState.isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              {last ? 'Create event' : 'Next'}
              {last ? null : <ChevronRight aria-hidden="true" />}
            </Button>
          </div>
        </form>
      </div>
    </>
  )
}

function Review({ values }: { values: EventDetailsValues }) {
  const categories = useEventCategories()
  const input = toEventInput(values)
  const rows: [string, string][] = [
    ['Title', input.title],
    ['Category', categories.data?.find((c) => c.id === values.categoryId)?.name ?? '—'],
    ['When', input.startsAt ? eventWhen(input.startsAt, input.endsAt ?? null, values.timeZone).local : 'No dates yet'],
    ['Expected attendance', String(values.expectedAttendance)],
    ['Visibility', values.visibility],
    ['Description', input.description ?? '—'],
  ]
  return (
    <dl className="grid gap-3 text-sm sm:grid-cols-[180px_1fr]">
      {rows.map(([term, value]) => (
        <div key={term} className="contents">
          <dt className="font-medium text-muted-foreground">{term}</dt>
          <dd className="break-words whitespace-pre-line">{value}</dd>
        </div>
      ))}
    </dl>
  )
}
