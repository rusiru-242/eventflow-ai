const show = (value: unknown): string => {
  if (value === undefined || value === null) return '—'
  return typeof value === 'string' ? value : JSON.stringify(value)
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

/** Turns the stored JSON of an audit entry into rows: before/after side by side, anything else as field and value. */
export function ChangeTable({ changes }: { changes: unknown }) {
  if (!isRecord(changes) || Object.keys(changes).length === 0) {
    return <p className="text-sm text-muted-foreground">No details were recorded.</p>
  }
  const before = isRecord(changes.before) ? changes.before : undefined
  const after = isRecord(changes.after) ? changes.after : undefined
  const diff = before !== undefined || after !== undefined
  const fields = diff ? [...new Set([...Object.keys(before ?? {}), ...Object.keys(after ?? {})])] : Object.keys(changes)
  const rest = diff ? Object.keys(changes).filter((k) => k !== 'before' && k !== 'after') : []

  return (
    <table className="w-full table-fixed text-sm">
      <caption className="sr-only">Recorded changes</caption>
      <thead>
        <tr className="border-b text-left">
          <th scope="col" className="py-2 pr-2">
            Field
          </th>
          {diff ? (
            <>
              <th scope="col" className="py-2 pr-2">
                Before
              </th>
              <th scope="col" className="py-2">
                After
              </th>
            </>
          ) : (
            <th scope="col" className="py-2">
              Value
            </th>
          )}
        </tr>
      </thead>
      <tbody>
        {fields.map((field) => (
          <tr key={field} className="border-b align-top">
            <th scope="row" className="py-2 pr-2 text-left font-medium break-words">
              {field}
            </th>
            {diff ? (
              <>
                <td className="py-2 pr-2 break-words">{show(before?.[field])}</td>
                <td className="py-2 break-words">{show(after?.[field])}</td>
              </>
            ) : (
              <td className="py-2 break-words">{show(changes[field])}</td>
            )}
          </tr>
        ))}
        {rest.map((field) => (
          <tr key={field} className="border-b align-top">
            <th scope="row" className="py-2 pr-2 text-left font-medium break-words">
              {field}
            </th>
            <td colSpan={2} className="py-2 break-words">
              {show(changes[field])}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
