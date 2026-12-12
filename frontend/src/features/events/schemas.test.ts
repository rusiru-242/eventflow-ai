import { describe, expect, it } from 'vitest'
import { eventFormSchema, moneySchema, ticketTypeFormSchema, utcIsoSchema } from '@/features/events/schemas'

const event = {
  title: 'Harbour Jazz Night',
  description: null,
  categoryId: '0193b6a0-7c4e-7a3e-9d1e-1f2a3b4c5d6e',
  timeZone: 'Asia/Colombo',
  expectedAttendance: 100,
  visibility: 'Public' as const,
  startsAt: '2027-03-01T13:30:00Z',
  endsAt: '2027-03-01T17:30:00Z',
}

describe('form schemas', () => {
  it('accepts only explicit UTC times, like the API', () => {
    expect(utcIsoSchema.safeParse('2027-03-01T09:30:00Z').success).toBe(true)
    expect(utcIsoSchema.safeParse('2027-03-01T09:30:00+00:00').success).toBe(true)
    expect(utcIsoSchema.safeParse('2027-03-01T09:30:00').success).toBe(false)
    expect(utcIsoSchema.safeParse('2027-03-01T09:30:00+05:30').success).toBe(false)
  })

  it('accepts money as a string with up to two decimals', () => {
    expect(moneySchema.safeParse('1500').success).toBe(true)
    expect(moneySchema.safeParse('1500.50').success).toBe(true)
    expect(moneySchema.safeParse('1500.555').success).toBe(false)
    expect(moneySchema.safeParse('-1').success).toBe(false)
  })

  it('needs both dates or neither, with the end after the start', () => {
    expect(eventFormSchema.safeParse(event).success).toBe(true)
    expect(eventFormSchema.safeParse({ ...event, startsAt: null, endsAt: null }).success).toBe(true)
    expect(eventFormSchema.safeParse({ ...event, endsAt: null }).success).toBe(false)
    const reversed = eventFormSchema.safeParse({ ...event, endsAt: '2027-03-01T10:00:00Z' })
    expect(reversed.success).toBe(false)
    expect(reversed.error?.issues[0]?.path).toEqual(['endsAt'])
  })

  it('checks ticket type capacity and sales window', () => {
    const ticketType = {
      name: 'General',
      price: '1500.00',
      currency: null,
      capacity: 10,
      salesStartsAt: null,
      salesEndsAt: null,
    }
    expect(ticketTypeFormSchema.safeParse(ticketType).success).toBe(true)
    expect(ticketTypeFormSchema.safeParse({ ...ticketType, capacity: 0 }).success).toBe(false)
    expect(
      ticketTypeFormSchema.safeParse({
        ...ticketType,
        salesStartsAt: '2027-02-01T00:00:00Z',
        salesEndsAt: '2027-01-01T00:00:00Z',
      }).success,
    ).toBe(false)
  })
})
