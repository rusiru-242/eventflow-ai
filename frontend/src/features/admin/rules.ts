/** Client-side mirrors of the API's budget rule parameters and approval condition grammar; the API validates again. */

export const BUDGET_CATEGORIES = ['Venue', 'Equipment', 'Catering', 'Staffing', 'Marketing', 'Other'] as const

export const RULE_TYPES = {
  TotalWithinLimit: { label: 'Total within the budget limit', category: false, percent: null },
  CategoryShareMax: { label: 'Category share at most', category: true, percent: 'maxPercent' },
  ItemAmountMax: { label: 'No single line above', category: false, percent: 'maxPercentOfTotal' },
  ContingencyMin: { label: 'Category share at least', category: true, percent: 'minPercent' },
} as const

export type RuleType = keyof typeof RULE_TYPES

export interface RuleForm {
  code: string
  name: string
  ruleType: RuleType
  severity: 'Warning' | 'Blocking'
  category: string
  percent: string
  isActive: boolean
}

export function ruleErrors(form: RuleForm, creating: boolean): Partial<Record<'code' | 'name' | 'percent', string>> {
  const errors: Partial<Record<'code' | 'name' | 'percent', string>> = {}
  if (creating && !form.code.trim()) errors.code = 'Enter a code.'
  if (!form.name.trim()) errors.name = 'Enter a name.'
  if (RULE_TYPES[form.ruleType].percent) {
    const value = Number(form.percent)
    if (!/^\d+(\.\d{1,2})?$/.test(form.percent.trim()) || value <= 0 || value > 100) {
      errors.percent = 'Enter a percentage above 0 and at most 100, with up to two decimals.'
    }
  }
  return errors
}

export function ruleParameters(form: RuleForm): Record<string, string | number> {
  const type = RULE_TYPES[form.ruleType]
  return {
    ...(type.category ? { category: form.category } : {}),
    ...(type.percent ? { [type.percent]: Number(form.percent) } : {}),
  }
}

// ---- Approval policy conditions ----------------------------------------------------------------------------------

export const CONDITION_FIELDS: readonly { value: string; label: string; text?: boolean }[] = [
  { value: 'budget.total', label: 'Budget total' },
  { value: 'budget.limit', label: 'Budget limit' },
  { value: 'event.expectedAttendance', label: 'Expected attendance' },
  { value: 'event.durationHours', label: 'Duration (hours)' },
  { value: 'event.categorySlug', label: 'Event category (slug)', text: true },
  ...BUDGET_CATEGORIES.map((c) => ({ value: `budget.categoryTotals.${c}`, label: `${c} total` })),
]

export const CONDITION_OPS = [
  { value: 'eq', label: 'equals' },
  { value: 'ne', label: 'does not equal' },
  { value: 'gt', label: 'is more than' },
  { value: 'gte', label: 'is at least' },
  { value: 'lt', label: 'is less than' },
  { value: 'lte', label: 'is at most' },
  { value: 'in', label: 'is one of' },
] as const

export const TEXT_OPS = new Set(['eq', 'ne', 'in'])

export interface ConditionRow {
  field: string
  op: string
  /** For `in`, comma separated. */
  value: string
}

export interface ConditionDraft {
  match: 'all' | 'any'
  rows: ConditionRow[]
}

export function isTextField(field: string): boolean {
  return CONDITION_FIELDS.some((f) => f.value === field && f.text)
}

export function rowError(row: ConditionRow): string | undefined {
  const text = isTextField(row.field)
  if (text && !TEXT_OPS.has(row.op)) return 'This field is text: use equals, does not equal or is one of.'
  const values = row.op === 'in' ? row.value.split(',').map((v) => v.trim()) : [row.value.trim()]
  if (values.some((v) => v === '')) return 'Enter a value.'
  if (!text && values.some((v) => !Number.isFinite(Number(v)))) return 'Enter a number.'
  return undefined
}

/** The API's JSON: `{}` (always), or `{all|any: [{field, op, value}]}`. */
export function toCondition(draft: ConditionDraft): Record<string, unknown> {
  if (draft.rows.length === 0) return {}
  return {
    [draft.match]: draft.rows.map((row) => {
      const convert = (v: string) => (isTextField(row.field) ? v.trim() : Number(v))
      return {
        field: row.field,
        op: row.op,
        value: row.op === 'in' ? row.value.split(',').map(convert) : convert(row.value),
      }
    }),
  }
}

export function fromCondition(condition: unknown): ConditionDraft {
  const source = (condition ?? {}) as { all?: unknown; any?: unknown }
  const match = Array.isArray(source.any) ? 'any' : 'all'
  const list = (Array.isArray(source[match]) ? source[match] : []) as { field: string; op: string; value: unknown }[]
  return {
    match,
    rows: list.map((c) => ({
      field: c.field,
      op: c.op,
      value: Array.isArray(c.value) ? c.value.join(', ') : String(c.value as string | number),
    })),
  }
}
