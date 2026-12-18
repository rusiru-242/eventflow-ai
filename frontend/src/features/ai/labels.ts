/** "check_venue" → "Check venue". */
export function stepLabel(key: string): string {
  const words = key.replaceAll('_', ' ')
  return words.charAt(0).toUpperCase() + words.slice(1)
}

/** A run's kind as the admin monitor shows it. */
export function kindLabel(kind: string): string {
  return kind === 'venue_search'
    ? 'Venue search'
    : kind === 'resource_search'
      ? 'Equipment search'
      : kind === 'budget_check'
        ? 'Budget check'
        : 'Planning'
}

/** 850 → "850 ms", 4250 → "4.3 s", 95000 → "1 min 35 s". */
export function durationLabel(ms: number): string {
  if (ms < 1000) return `${String(Math.round(ms))} ms`
  if (ms < 60_000) return `${(ms / 1000).toFixed(1)} s`
  const seconds = Math.round(ms / 1000)
  return `${String(Math.floor(seconds / 60))} min ${String(seconds % 60)} s`
}

/** Said on every proposal that carries a plan, whoever reads it. */
export const SUGGESTION_LABEL = 'AI-generated suggestion — review before accepting'
