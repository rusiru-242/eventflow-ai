/** Seats left as words: "Sold out", "3 seats left", "120 seats". Null when the event has no ticket types yet. */
export function seatsLabel(seats: number | null | undefined): string | null {
  if (seats === null || seats === undefined) return null
  if (seats <= 0) return 'Sold out'
  if (seats <= 10) return `${String(seats)} ${seats === 1 ? 'seat' : 'seats'} left`
  return `${String(seats)} seats left`
}

/** A yyyy-mm-dd date input as the UTC instant of that local midnight (end of day for `to`). */
export function dateParamToUtc(value: string | null, endOfDay = false): string | undefined {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return undefined
  const [year, month, day] = value.split('-').map(Number) as [number, number, number]
  const local = endOfDay ? new Date(year, month - 1, day, 23, 59, 59, 999) : new Date(year, month - 1, day)
  return Number.isNaN(local.getTime()) ? undefined : local.toISOString()
}

/** The list filters, read from (and written to) the URL so a search can be shared and survives a reload. */
export function readFilters(params: URLSearchParams) {
  const page = Number(params.get('page') ?? '1')
  return {
    q: params.get('q') ?? '',
    category: params.get('category') ?? '',
    from: params.get('from') ?? '',
    to: params.get('to') ?? '',
    page: Number.isInteger(page) && page > 0 ? page : 1,
  }
}

/** A text field of a submitted form ('' when missing). */
export function formText(form: FormData, name: string): string {
  const value = form.get(name)
  return typeof value === 'string' ? value : ''
}
