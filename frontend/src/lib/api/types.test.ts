import { describe, expect, it } from 'vitest'
import { idempotencyKeyFor, ifMatch, toQuery } from '@/lib/api/types'

describe('API helpers', () => {
  it('builds query strings without empty values', () => {
    expect(toQuery({ page: 2, q: 'jazz night', status: undefined, sort: '' })).toBe('?page=2&q=jazz+night')
    expect(toQuery({})).toBe('')
  })

  it('quotes versions for If-Match', () => {
    expect(ifMatch('41')).toEqual({ 'If-Match': '"41"' })
  })

  it('gives one idempotency key per variables object', () => {
    const call = { eventId: 'e1' }
    expect(idempotencyKeyFor(call)).toEqual(idempotencyKeyFor(call))
    expect(idempotencyKeyFor({ eventId: 'e1' })).not.toEqual(idempotencyKeyFor(call))
  })
})
