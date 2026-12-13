import { Plus, Trash2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import {
  CONDITION_FIELDS,
  CONDITION_OPS,
  isTextField,
  rowError,
  TEXT_OPS,
  toCondition,
  type ConditionDraft,
  type ConditionRow,
} from '@/features/admin/rules'
import { selectClass } from '@/features/organizer/ui'

/** Rows of field / operator / value, matched by "all" or "any", with a preview of the JSON the API receives. */
export function ConditionBuilder({
  value,
  onChange,
  showErrors,
}: {
  value: ConditionDraft
  onChange: (value: ConditionDraft) => void
  showErrors: boolean
}) {
  const update = (index: number, patch: Partial<ConditionRow>) => {
    onChange({ ...value, rows: value.rows.map((row, i) => (i === index ? { ...row, ...patch } : row)) })
  }

  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="mb-2 text-sm font-medium">Condition</legend>
      {value.rows.length > 1 ? (
        <label className="flex items-center gap-2 text-sm">
          Match
          <select
            className={selectClass}
            value={value.match}
            onChange={(e) => {
              onChange({ ...value, match: e.target.value as ConditionDraft['match'] })
            }}
          >
            <option value="all">all of these</option>
            <option value="any">any of these</option>
          </select>
        </label>
      ) : null}
      {value.rows.length === 0 ? (
        <p className="text-sm text-muted-foreground">No conditions: the policy matches every request.</p>
      ) : null}
      {value.rows.map((row, index) => {
        const n = String(index + 1)
        const error = showErrors ? rowError(row) : undefined
        return (
          <div key={index} className="flex flex-col gap-1">
            <div className="grid gap-2 sm:grid-cols-[1fr_auto_1fr_auto]">
              <select
                aria-label={`Field ${n}`}
                className={selectClass}
                value={row.field}
                onChange={(e) => {
                  const field = e.target.value
                  update(index, { field, ...(isTextField(field) && !TEXT_OPS.has(row.op) ? { op: 'eq' } : {}) })
                }}
              >
                {CONDITION_FIELDS.map((f) => (
                  <option key={f.value} value={f.value}>
                    {f.label}
                  </option>
                ))}
              </select>
              <select
                aria-label={`Operator ${n}`}
                className={selectClass}
                value={row.op}
                onChange={(e) => {
                  update(index, { op: e.target.value })
                }}
              >
                {CONDITION_OPS.filter((op) => !isTextField(row.field) || TEXT_OPS.has(op.value)).map((op) => (
                  <option key={op.value} value={op.value}>
                    {op.label}
                  </option>
                ))}
              </select>
              <Input
                aria-label={`Value ${n}`}
                aria-invalid={error ? true : undefined}
                placeholder={row.op === 'in' ? 'Comma separated' : 'Value'}
                value={row.value}
                onChange={(e) => {
                  update(index, { value: e.target.value })
                }}
              />
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Remove condition ${n}`}
                onClick={() => {
                  onChange({ ...value, rows: value.rows.filter((_, i) => i !== index) })
                }}
              >
                <Trash2 aria-hidden="true" />
              </Button>
            </div>
            {error ? <p className="text-sm text-destructive">{error}</p> : null}
          </div>
        )
      })}
      <div>
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={() => {
            onChange({ ...value, rows: [...value.rows, { field: 'budget.total', op: 'gt', value: '' }] })
          }}
        >
          <Plus aria-hidden="true" />
          Add condition
        </Button>
      </div>
      <details className="text-sm">
        <summary className="cursor-pointer">JSON preview</summary>
        <pre className="mt-2 overflow-x-auto rounded-md bg-muted p-3 text-xs" tabIndex={0}>
          {JSON.stringify(toCondition(value), null, 2)}
        </pre>
      </details>
    </fieldset>
  )
}
