import { Bar, BarChart, CartesianGrid, LabelList, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { DashboardEvent, OrganizerDashboard } from '@/lib/api/types'
import { statusLabel } from '@/lib/statuses'

/**
 * The dashboard's two charts (Recharts is loaded only with this chunk). Each is a single series in one hue, so there
 * is no legend: the section title says what is plotted. Bars are at most 20px thick with a 4px rounded end, the
 * value sits at the tip, a tooltip shows the detail and each chart has a table view (docs/UI_DESIGN_SYSTEM.md, Charts).
 */
const BAR = 20
const ROW = 36
const AXIS_TICK = { fill: 'var(--muted-foreground)', fontSize: 12 }
const LABEL = { fill: 'var(--foreground)', fontSize: 12 }

function TooltipBox({ title, lines }: { title: string; lines: string[] }) {
  return (
    <div className="rounded-md border bg-popover px-3 py-2 text-xs text-popover-foreground shadow-md">
      <p className="font-medium">{title}</p>
      {lines.map((line) => (
        <p key={line} className="text-muted-foreground">
          {line}
        </p>
      ))}
    </div>
  )
}

function TableView({ caption, head, rows }: { caption: string; head: string[]; rows: string[][] }) {
  return (
    <details className="text-sm">
      <summary className="cursor-pointer text-muted-foreground hover:text-foreground">Show as table</summary>
      <table className="mt-2 w-full text-left">
        <caption className="sr-only">{caption}</caption>
        <thead>
          <tr className="border-b">
            {head.map((cell) => (
              <th key={cell} scope="col" className="py-1 pr-3 font-medium">
                {cell}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.join('|')} className="border-b last:border-0">
              {row.map((cell, index) => (
                <td key={index} className="py-1 pr-3 tabular-nums">
                  {cell}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </details>
  )
}

/** One series of counts per category, drawn as horizontal bars. */
export function CountBarChart({
  rows,
  caption,
  head,
  unit,
}: {
  rows: { name: string; count: number }[]
  caption: string
  head: [string, string]
  unit: string
}) {
  return (
    <figure className="flex flex-col gap-2">
      <div role="img" aria-label={rows.map((row) => `${row.name}: ${String(row.count)}`).join(', ')}>
        <ResponsiveContainer width="100%" height={rows.length * ROW + 24}>
          <BarChart data={rows} layout="vertical" margin={{ top: 0, right: 32, bottom: 0, left: 0 }}>
            <CartesianGrid horizontal={false} stroke="var(--border)" />
            <XAxis type="number" allowDecimals={false} tick={AXIS_TICK} axisLine={false} tickLine={false} />
            <YAxis type="category" dataKey="name" width={140} tick={AXIS_TICK} axisLine={false} tickLine={false} />
            <Tooltip
              cursor={{ fill: 'var(--muted)' }}
              content={({ active, payload }) => {
                const row = active ? (payload[0]?.payload as (typeof rows)[number] | undefined) : undefined
                return row ? <TooltipBox title={row.name} lines={[`${String(row.count)} ${unit}`]} /> : null
              }}
            />
            <Bar dataKey="count" fill="var(--chart-1)" barSize={BAR} radius={[0, 4, 4, 0]} isAnimationActive={false}>
              <LabelList dataKey="count" position="right" style={LABEL} />
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      </div>
      <TableView caption={caption} head={head} rows={rows.map((row) => [row.name, String(row.count)])} />
    </figure>
  )
}

export function EventsByStatusChart({ data }: { data: OrganizerDashboard['eventsByStatus'] }) {
  const rows = data.filter((row) => row.count > 0).map((row) => ({ name: statusLabel(row.status), count: row.count }))
  return <CountBarChart rows={rows} caption="Events by status" head={['Status', 'Events']} unit="events" />
}

export function RegistrationsChart({ events }: { events: DashboardEvent[] }) {
  const rows = events.map((event) => ({
    name: event.title.length > 24 ? `${event.title.slice(0, 23)}…` : event.title,
    title: event.title,
    registered: event.registered,
    capacity: event.capacity,
    percent: event.capacity > 0 ? Math.round((event.registered / event.capacity) * 100) : 0,
  }))
  return (
    <figure className="flex flex-col gap-2">
      <div role="img" aria-label={rows.map((row) => `${row.title}: ${String(row.percent)}% of seats taken`).join(', ')}>
        <ResponsiveContainer width="100%" height={rows.length * ROW + 24}>
          <BarChart data={rows} layout="vertical" margin={{ top: 0, right: 40, bottom: 0, left: 0 }}>
            <CartesianGrid horizontal={false} stroke="var(--border)" />
            <XAxis
              type="number"
              domain={[0, 100]}
              ticks={[0, 25, 50, 75, 100]}
              tickFormatter={(value: number) => `${String(value)}%`}
              tick={AXIS_TICK}
              axisLine={false}
              tickLine={false}
            />
            <YAxis type="category" dataKey="name" width={170} tick={AXIS_TICK} axisLine={false} tickLine={false} />
            <Tooltip
              cursor={{ fill: 'var(--muted)' }}
              content={({ active, payload }) => {
                const row = active ? (payload[0]?.payload as (typeof rows)[number] | undefined) : undefined
                return row ? (
                  <TooltipBox
                    title={row.title}
                    lines={[`${String(row.registered)} of ${String(row.capacity)} seats`, `${String(row.percent)}%`]}
                  />
                ) : null
              }}
            />
            <Bar
              dataKey="percent"
              // Without it an event with no registrations gets no track and no "0%".
              minPointSize={1}
              fill="var(--chart-1)"
              barSize={BAR}
              radius={[0, 4, 4, 0]}
              background={{ fill: 'var(--muted)', radius: 4 }}
              isAnimationActive={false}
            >
              <LabelList dataKey="percent" position="right" formatter={(value) => `${String(value)}%`} style={LABEL} />
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      </div>
      <TableView
        caption="Registrations by upcoming event"
        head={['Event', 'Registered', 'Capacity', 'Taken']}
        rows={rows.map((row) => [row.title, String(row.registered), String(row.capacity), `${String(row.percent)}%`])}
      />
    </figure>
  )
}
