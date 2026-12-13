import { CircleCheck, CircleDashed, Clock, TriangleAlert } from 'lucide-react'
import { Link } from 'react-router-dom'
import type { Readiness } from '@/lib/api/types'
import { formatDateTime, relativeTime } from '@/lib/dates'

const STEP_LABELS: Record<string, string> = {
  submit: 'submit',
  schedule: 'schedule',
  publish: 'publish',
  complete: 'complete',
}

/** The API's links are app-relative paths; anything else is shown without a link. */
function appLink(link: string | null | undefined): string | null {
  return link && link.startsWith('/') && !link.startsWith('//') ? link : null
}

const UTC_TIME = /\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?Z/g

/** The API writes times in its sentences as UTC ISO-8601; show them in the event's time zone. */
function localTimes(text: string, timeZone: string): string {
  return text.replace(UTC_TIME, (iso) => formatDateTime(iso, timeZone))
}

/**
 * The readiness checklist: each item says whether it is done, what is missing and where to fix it. Done/not done is
 * an icon AND text, never colour alone.
 */
export function ReadinessChecklist({ readiness, timeZone }: { readiness: Readiness; timeZone: string }) {
  const done = readiness.items.filter((item) => item.ok).length
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-muted-foreground">
        {done} of {readiness.items.length} done
      </p>
      <ul className="flex flex-col divide-y rounded-xl border bg-card">
        {readiness.items.map((item) => {
          const to = appLink(item.link)
          return (
            <li key={item.key} className="flex gap-3 p-4">
              {item.ok ? (
                <CircleCheck className="mt-0.5 size-5 shrink-0 text-status-success-foreground" aria-hidden="true" />
              ) : (
                <CircleDashed className="mt-0.5 size-5 shrink-0 text-muted-foreground" aria-hidden="true" />
              )}
              <div className="flex min-w-0 flex-1 flex-col gap-1">
                <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                  <span className="font-medium">{item.label}</span>
                  <span className="sr-only">{item.ok ? '(done)' : '(to do)'}</span>
                  {item.requiredFor.length > 0 ? (
                    <span className="text-xs text-muted-foreground">
                      Needed to {item.requiredFor.map((step) => STEP_LABELS[step] ?? step).join(', ')}
                    </span>
                  ) : null}
                </div>
                <p className="text-sm text-muted-foreground">{localTimes(item.detail, timeZone)}</p>
                {item.expiresAt ? (
                  <p className="inline-flex items-center gap-1 text-xs text-status-warning-foreground">
                    <Clock className="size-3.5" aria-hidden="true" />
                    Hold expires {relativeTime(item.expiresAt)}
                  </p>
                ) : null}
              </div>
              {to && !item.ok ? (
                <Link to={to} className="shrink-0 self-center text-sm font-medium text-primary hover:underline">
                  Fix<span className="sr-only">: {item.label}</span>
                </Link>
              ) : null}
            </li>
          )
        })}
      </ul>
      {readiness.warnings.length > 0 ? (
        <ul className="flex flex-col gap-2" aria-label="Budget warnings">
          {readiness.warnings.map((warning) => (
            <li
              key={warning.ruleCode}
              className="flex gap-2 rounded-lg border border-status-warning-foreground/30 bg-status-warning px-3 py-2 text-sm text-status-warning-foreground"
            >
              <TriangleAlert className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
              <span>
                <span className="font-medium">Warning:</span> {warning.message}
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  )
}
