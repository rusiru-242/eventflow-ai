/** "check_venue" → "Check venue". */
export function stepLabel(key: string): string {
  const words = key.replaceAll('_', ' ')
  return words.charAt(0).toUpperCase() + words.slice(1)
}

/** Said on every proposal that carries a plan, whoever reads it. */
export const SUGGESTION_LABEL = 'AI-generated suggestion — review before accepting'
