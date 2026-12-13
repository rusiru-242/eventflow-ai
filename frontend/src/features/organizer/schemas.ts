import { z } from 'zod'
import type { EventInput, EventResponse, PlanningRequestInput } from '@/lib/api/types'
import { utcToZonedLocal, zonedLocalToUtc } from '@/lib/dates'

/**
 * The organizer's event form (the new-event wizard and the Overview edit form). Times are entered as wall-clock
 * times in the event's own time zone and sent to the API as UTC; the API validates everything again.
 */
export const eventDetailsSchema = z
  .object({
    title: z.string().trim().min(1, 'Enter a title.').max(200, 'Use at most 200 characters.'),
    description: z.string().max(10_000, 'Use at most 10,000 characters.'),
    categoryId: z.string().min(1, 'Choose a category.'),
    timeZone: z.string().min(1, 'Choose a time zone.').max(64),
    startsLocal: z.string(),
    endsLocal: z.string(),
    expectedAttendance: z
      .number({ error: 'Enter a number of people.' })
      .int('Use a whole number.')
      .min(0, 'Use 0 or more.')
      .max(1_000_000, 'Use at most 1,000,000.'),
    visibility: z.enum(['Public', 'Private']),
  })
  .refine((v) => (v.startsLocal === '') === (v.endsLocal === ''), {
    error: 'Give both a start and an end, or neither.',
    path: ['endsLocal'],
  })
  .refine((v) => v.startsLocal === '' || zonedLocalToUtc(v.startsLocal, v.timeZone) !== null, {
    error: 'Enter a valid date and time.',
    path: ['startsLocal'],
  })
  .refine(
    (v) => {
      if (v.startsLocal === '' || v.endsLocal === '') return true
      const start = zonedLocalToUtc(v.startsLocal, v.timeZone)
      const end = zonedLocalToUtc(v.endsLocal, v.timeZone)
      return start !== null && end !== null && Date.parse(end) > Date.parse(start)
    },
    { error: 'The end must be after the start.', path: ['endsLocal'] },
  )

export type EventDetailsValues = z.infer<typeof eventDetailsSchema>

export const EVENT_FIELDS = [
  'title',
  'description',
  'categoryId',
  'timeZone',
  'startsLocal',
  'endsLocal',
  'expectedAttendance',
  'visibility',
] as const satisfies readonly (keyof EventDetailsValues)[]

export function viewerTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'
}

export function emptyEventValues(timeZone: string = viewerTimeZone()): EventDetailsValues {
  return {
    title: '',
    description: '',
    categoryId: '',
    timeZone,
    startsLocal: '',
    endsLocal: '',
    expectedAttendance: 0,
    visibility: 'Public',
  }
}

export function eventValuesFrom(event: EventResponse): EventDetailsValues {
  return {
    title: event.title,
    description: event.description ?? '',
    categoryId: event.category.id,
    timeZone: event.timeZone,
    startsLocal: event.startsAt ? utcToZonedLocal(event.startsAt, event.timeZone) : '',
    endsLocal: event.endsAt ? utcToZonedLocal(event.endsAt, event.timeZone) : '',
    expectedAttendance: event.expectedAttendance,
    visibility: event.visibility,
  }
}

/** The API body (UTC times). */
export function toEventInput(values: EventDetailsValues): EventInput {
  return {
    title: values.title.trim(),
    description: values.description.trim() === '' ? null : values.description,
    categoryId: values.categoryId,
    timeZone: values.timeZone,
    expectedAttendance: values.expectedAttendance,
    visibility: values.visibility,
    startsAt: values.startsLocal ? zonedLocalToUtc(values.startsLocal, values.timeZone) : null,
    endsAt: values.endsLocal ? zonedLocalToUtc(values.endsLocal, values.timeZone) : null,
  }
}

/** The time zones the browser knows, with the current one first if it is missing. */
export function timeZoneOptions(current: string): string[] {
  const all = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : []
  const list = all.includes('UTC') ? all : ['UTC', ...all]
  return list.includes(current) ? list : [current, ...list]
}

// ---- AI planning request (mirrors PlanningRequestInputValidator) ----------------------------------------------

const moneyText = /^\d{1,12}(\.\d{1,2})?$/

export const planningSchema = z
  .object({
    objectives: z
      .string()
      .trim()
      .min(1, 'Describe what the event should achieve.')
      .max(4000, 'Use at most 4,000 characters.'),
    expectedAttendance: z
      .number({ error: 'Enter a number of people.' })
      .int('Use a whole number.')
      .min(1, 'At least 1 person.')
      .max(100_000, 'Use at most 100,000.'),
    format: z.enum(['InPerson', 'Hybrid', 'Online']),
    fromLocal: z.string(),
    toLocal: z.string(),
    durationHours: z
      .string()
      .refine((v) => v === '' || (/^\d{1,3}(\.\d{1,2})?$/.test(v) && Number(v) > 0 && Number(v) <= 720), {
        error: 'Use more than 0 and at most 720 hours, with up to 2 decimals.',
      }),
    features: z.string().max(2000),
    equipment: z
      .array(
        z.object({
          name: z.string().trim().min(1, 'Name the item.').max(200),
          quantity: z.number({ error: 'Enter a quantity.' }).int().min(1, 'At least 1.').max(10_000),
        }),
      )
      .max(50, 'Up to 50 items.'),
    budgetLimit: z
      .string()
      .trim()
      .refine((v) => v === '' || moneyText.test(v), {
        error: 'Enter an amount such as 250000 or 250000.50.',
      }),
    notes: z.string().max(4000, 'Use at most 4,000 characters.'),
  })
  .refine((v) => (v.fromLocal === '') === (v.toLocal === ''), {
    error: 'Give both ends of the window, or neither.',
    path: ['toLocal'],
  })
  .refine((v) => v.fromLocal === '' || v.toLocal === '' || v.toLocal > v.fromLocal, {
    error: 'The window must end after it starts.',
    path: ['toLocal'],
  })
  .refine(
    (v) =>
      v.features
        .split(',')
        .map((f) => f.trim())
        .filter(Boolean).length <= 20,
    { error: 'Up to 20 features.', path: ['features'] },
  )

export type PlanningValues = z.infer<typeof planningSchema>

export function toPlanningInput(values: PlanningValues, timeZone: string): PlanningRequestInput {
  const from = values.fromLocal ? zonedLocalToUtc(values.fromLocal, timeZone) : null
  const to = values.toLocal ? zonedLocalToUtc(values.toLocal, timeZone) : null
  const features = values.features
    .split(',')
    .map((f) => f.trim())
    .filter(Boolean)
  return {
    objectives: values.objectives.trim(),
    requirements: {
      expectedAttendance: values.expectedAttendance,
      format: values.format,
      ...(from && to ? { preferredWindow: { from, to } } : {}),
      durationHours: values.durationHours === '' ? null : Number(values.durationHours),
      requiredVenueFeatures: features,
      equipmentWishes: values.equipment.map((item) => ({ categoryOrItem: item.name.trim(), quantity: item.quantity })),
      budgetLimit: values.budgetLimit === '' ? null : values.budgetLimit,
      currency: null,
      notes: values.notes.trim() === '' ? null : values.notes.trim(),
    },
  }
}
