import { z } from 'zod'
import type { EventInput, TicketTypeInput } from '@/lib/api/types'

/**
 * Client-side checks for the event and ticket-type forms of the next phases. They mirror the API's validators
 * (EventContracts.cs); the API still validates everything, these only give earlier feedback.
 */

/** UTC ISO-8601 with an explicit `Z` or `+00:00`, the only time format the API accepts. */
export const utcIsoSchema = z
  .string()
  .regex(
    /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|\+00:00)$/,
    'Use a UTC time, for example 2027-03-01T09:30:00Z.',
  )

/** Money as the API expects it: a non-negative amount with up to 2 decimals, as a string. */
export const moneySchema = z
  .string()
  .trim()
  .regex(/^\d{1,12}(\.\d{1,2})?$/, 'Enter an amount such as 1500 or 1500.50.')

export const eventFormSchema = z
  .object({
    title: z.string().trim().min(1, 'Enter a title.').max(200, 'Use at most 200 characters.'),
    description: z.string().max(10_000, 'Use at most 10,000 characters.').nullable(),
    categoryId: z.uuid('Choose a category.'),
    timeZone: z.string().min(1).max(64),
    expectedAttendance: z.number().int().min(0).max(1_000_000),
    visibility: z.enum(['Public', 'Private']),
    startsAt: utcIsoSchema.nullable(),
    endsAt: utcIsoSchema.nullable(),
  })
  .refine((v) => (v.startsAt === null) === (v.endsAt === null), {
    error: 'Give both a start and an end, or neither.',
    path: ['endsAt'],
  })
  .refine((v) => v.startsAt === null || v.endsAt === null || Date.parse(v.endsAt) > Date.parse(v.startsAt), {
    error: 'The end must be after the start.',
    path: ['endsAt'],
  }) satisfies z.ZodType<EventInput>

export type EventFormValues = z.infer<typeof eventFormSchema>

export const ticketTypeFormSchema = z
  .object({
    name: z.string().trim().min(1, 'Enter a name.').max(100, 'Use at most 100 characters.'),
    price: moneySchema,
    currency: z.string().length(3).nullable(),
    capacity: z.number().int().min(1, 'At least 1 seat.').max(1_000_000),
    salesStartsAt: utcIsoSchema.nullable(),
    salesEndsAt: utcIsoSchema.nullable(),
  })
  .refine(
    (v) =>
      v.salesStartsAt === null || v.salesEndsAt === null || Date.parse(v.salesEndsAt) > Date.parse(v.salesStartsAt),
    { error: 'Sales must end after they start.', path: ['salesEndsAt'] },
  ) satisfies z.ZodType<TicketTypeInput>

export type TicketTypeFormValues = z.infer<typeof ticketTypeFormSchema>
