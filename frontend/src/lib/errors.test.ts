import { describe, expect, it } from 'vitest'
import { ApiError } from '@/lib/api-client'
import { describeError } from '@/lib/errors'

describe('describeError', () => {
  it('tells the person how long to wait after a 429', () => {
    const error = new ApiError('Too many requests. Try again later.', 429, {
      problemType: 'urn:eventflow:problems:rate-limited',
      retryAfterSeconds: 42,
    })
    expect(describeError(error)).toEqual({
      title: 'Too many requests. Try again later.',
      detail: 'Try again in 42 seconds.',
    })
  })

  it('says "1 second" in the singular and keeps a server detail', () => {
    const error = new ApiError('Slow down', 429, { retryAfterSeconds: 1, detail: 'Scans are limited.' })
    expect(describeError(error).detail).toBe('Scans are limited. Try again in 1 second.')
  })

  it('leaves other errors and non-API errors alone', () => {
    expect(describeError(new ApiError('Nope', 409, { detail: 'Stale' }))).toEqual({ title: 'Nope', detail: 'Stale' })
    expect(describeError(new Error('x'))).toEqual({ title: 'Something went wrong. Try again.' })
  })
})
