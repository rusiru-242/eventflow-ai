import { describe, expect, it } from 'vitest'
import { eventDetailsSchema, emptyEventValues, toEventInput, toPlanningInput } from '@/features/organizer/schemas'
import { utcToZonedLocal, zonedLocalToUtc } from '@/lib/dates'

describe('zoned times', () => {
  it('reads a wall-clock time in the event zone as UTC and back', () => {
    expect(zonedLocalToUtc('2027-03-01T19:00', 'Asia/Colombo')).toBe('2027-03-01T13:30:00Z')
    expect(zonedLocalToUtc('2027-07-01T09:00', 'Europe/London')).toBe('2027-07-01T08:00:00Z')
    expect(zonedLocalToUtc('2027-01-15T09:00', 'Europe/London')).toBe('2027-01-15T09:00:00Z')
    expect(zonedLocalToUtc('2027-03-01T19:00', 'UTC')).toBe('2027-03-01T19:00:00Z')
    expect(utcToZonedLocal('2027-03-01T13:30:00Z', 'Asia/Colombo')).toBe('2027-03-01T19:00')
    expect(utcToZonedLocal('2027-07-01T08:00:00Z', 'Europe/London')).toBe('2027-07-01T09:00')
  })

  it('moves a time in a DST gap forward and rejects malformed input', () => {
    // 2027-03-28 01:30 does not exist in London (clocks go from 01:00 to 02:00): it becomes 02:30 BST.
    expect(zonedLocalToUtc('2027-03-28T01:30', 'Europe/London')).toBe('2027-03-28T01:30:00Z')
    expect(zonedLocalToUtc('', 'UTC')).toBeNull()
    expect(zonedLocalToUtc('2027-03-01', 'UTC')).toBeNull()
  })
})

describe('event details schema', () => {
  const valid = { ...emptyEventValues('Asia/Colombo'), title: 'Launch', categoryId: 'c1' }

  it('needs both dates or neither, with the end after the start', () => {
    expect(eventDetailsSchema.safeParse(valid).success).toBe(true)
    expect(eventDetailsSchema.safeParse({ ...valid, startsLocal: '2027-03-01T19:00' }).success).toBe(false)
    expect(
      eventDetailsSchema.safeParse({ ...valid, startsLocal: '2027-03-01T19:00', endsLocal: '2027-03-01T18:00' })
        .success,
    ).toBe(false)
  })

  it('maps to the API body with UTC times and a null empty description', () => {
    expect(toEventInput({ ...valid, startsLocal: '2027-03-01T19:00', endsLocal: '2027-03-01T23:00' })).toEqual({
      title: 'Launch',
      description: null,
      categoryId: 'c1',
      timeZone: 'Asia/Colombo',
      expectedAttendance: 0,
      visibility: 'Public',
      startsAt: '2027-03-01T13:30:00Z',
      endsAt: '2027-03-01T17:30:00Z',
    })
  })
})

describe('planning input', () => {
  it('trims and splits the free-text fields and leaves out an empty window', () => {
    const input = toPlanningInput(
      {
        objectives: '  Grow the community ',
        expectedAttendance: 80,
        format: 'Hybrid',
        fromLocal: '',
        toLocal: '',
        durationHours: '3.5',
        features: 'projector, , wheelchair access',
        equipment: [{ name: ' Microphone ', quantity: 2 }],
        budgetLimit: '250000',
        notes: '',
      },
      'Asia/Colombo',
    )
    expect(input).toEqual({
      objectives: 'Grow the community',
      requirements: {
        expectedAttendance: 80,
        format: 'Hybrid',
        durationHours: 3.5,
        requiredVenueFeatures: ['projector', 'wheelchair access'],
        equipmentWishes: [{ categoryOrItem: 'Microphone', quantity: 2 }],
        budgetLimit: '250000',
        currency: null,
        notes: null,
      },
    })
  })
})
