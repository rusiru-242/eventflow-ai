import { describe, expect, it } from 'vitest'
import { dayKey, entriesOn, holdCountdown, viewDays } from '@/features/admin/calendar-model'
import { fromCondition, rowError, ruleErrors, ruleParameters, toCondition, type RuleForm } from '@/features/admin/rules'
import { settingError } from '@/features/admin/validation'
import type { Setting } from '@/lib/api/types'

describe('approval conditions', () => {
  it('round-trips the API shape, with lists for "in"', () => {
    const condition = {
      any: [
        { field: 'event.categorySlug', op: 'in', value: ['concert', 'expo'] },
        { field: 'budget.total', op: 'gte', value: 100 },
      ],
    }
    expect(toCondition(fromCondition(condition))).toEqual(condition)
    expect(toCondition(fromCondition({}))).toEqual({})
  })

  it('rejects empty, non-numeric and ordered comparisons on text', () => {
    expect(rowError({ field: 'budget.total', op: 'gt', value: '' })).toBe('Enter a value.')
    expect(rowError({ field: 'budget.total', op: 'in', value: '1, x' })).toBe('Enter a number.')
    expect(rowError({ field: 'event.categorySlug', op: 'gt', value: 'a' })).toContain('text')
    expect(rowError({ field: 'event.categorySlug', op: 'eq', value: 'concert' })).toBeUndefined()
  })
})

describe('budget rule parameters', () => {
  const form: RuleForm = {
    code: 'R',
    name: 'Rule',
    ruleType: 'ContingencyMin',
    severity: 'Warning',
    category: 'Other',
    percent: '7.5',
    isActive: true,
  }

  it('sends exactly the fields of the rule type', () => {
    expect(ruleParameters(form)).toEqual({ category: 'Other', minPercent: 7.5 })
    expect(ruleParameters({ ...form, ruleType: 'TotalWithinLimit' })).toEqual({})
    expect(ruleParameters({ ...form, ruleType: 'ItemAmountMax' })).toEqual({ maxPercentOfTotal: 7.5 })
  })

  it('checks the percentage', () => {
    expect(ruleErrors(form, true)).toEqual({})
    for (const percent of ['0', '101', '1.234', 'x']) {
      expect(ruleErrors({ ...form, percent }, true).percent).toBeDefined()
    }
  })
})

describe('calendar model', () => {
  it('covers a week from Monday and a month in whole weeks', () => {
    expect(viewDays('week', '2026-12-13')).toEqual([
      '2026-12-07',
      '2026-12-08',
      '2026-12-09',
      '2026-12-10',
      '2026-12-11',
      '2026-12-12',
      '2026-12-13',
    ])
    const month = viewDays('month', '2026-12-13')
    expect(month[0]).toBe('2026-11-30')
    expect(month.at(-1)).toBe('2027-01-03')
  })

  it('places entries on the day in the venue zone', () => {
    expect(dayKey('2026-12-13T20:00:00Z', 'Asia/Colombo')).toBe('2026-12-14')
    const entry = {
      id: '1',
      kind: 'Held' as const,
      title: 't',
      from: '2026-12-13T16:30:00Z',
      to: '2026-12-13T18:30:00Z',
    }
    expect(entriesOn([entry], '2026-12-13', 'Asia/Colombo')).toHaveLength(1)
    // Ends exactly at local midnight.
    expect(entriesOn([entry], '2026-12-14', 'Asia/Colombo')).toHaveLength(0)
  })

  it('counts down a hold', () => {
    const now = Date.parse('2026-12-13T10:00:00Z')
    expect(holdCountdown('2026-12-13T12:05:00Z', now)).toBe('Expires in 2 h 5 min')
    expect(holdCountdown('2026-12-13T09:00:00Z', now)).toBe('Expired')
  })
})

describe('settings', () => {
  const integer = { type: 'integer', min: 1, max: 168 } as Setting

  it('validates by type', () => {
    expect(settingError(integer, '24')).toBeUndefined()
    expect(settingError(integer, '0')).toBeDefined()
    expect(settingError(integer, '1.5')).toBeDefined()
    expect(settingError({ type: 'email' } as Setting, '')).toBeUndefined()
    expect(settingError({ type: 'email' } as Setting, 'nope')).toBeDefined()
  })
})
