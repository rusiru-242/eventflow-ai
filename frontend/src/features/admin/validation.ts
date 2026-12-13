import { z } from 'zod'
import type { Setting } from '@/lib/api/types'

/** Client-side check of one setting value; the API validates again. */
export function settingError(setting: Setting, value: string): string | undefined {
  if (setting.type === 'integer') {
    const n = Number(value)
    const min = setting.min ?? Number.MIN_SAFE_INTEGER
    const max = setting.max ?? Number.MAX_SAFE_INTEGER
    return value.trim() !== '' && Number.isInteger(n) && n >= min && n <= max
      ? undefined
      : `Enter a whole number from ${String(min)} to ${String(max)}.`
  }
  if (setting.type === 'email') {
    return value === '' || z.email().safeParse(value).success ? undefined : 'Enter a valid e-mail address, or nothing.'
  }
  if (setting.type === 'string') {
    const length = value.trim().length
    const min = setting.min ?? 0
    const max = setting.max ?? 1000
    return length >= min && length <= max ? undefined : `Use ${String(min)} to ${String(max)} characters.`
  }
  return undefined
}
