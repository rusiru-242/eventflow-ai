import { useId, type ComponentProps, type ReactNode } from 'react'
import { NavLink } from 'react-router-dom'
import { Label } from '@/components/ui/label'
import { usePermissions } from '@/features/auth/session'
import { selectClass } from '@/features/organizer/ui'
import { hasAnyPermission } from '@/lib/permissions'
import { cn } from '@/lib/utils'

/** A labelled native select (the most accessible choice on mobile). */
export function SelectField({
  label,
  className,
  children,
  ...props
}: ComponentProps<'select'> & { label: string; children: ReactNode }) {
  const id = useId()
  return (
    <div className={cn('flex min-w-0 flex-col gap-2', className)}>
      <Label htmlFor={id}>{label}</Label>
      <select id={id} className={selectClass} {...props}>
        {children}
      </select>
    </div>
  )
}

/** A label/value list. */
export function Facts({ rows }: { rows: readonly (readonly [string, ReactNode])[] }) {
  return (
    <dl className="grid gap-x-4 gap-y-2 rounded-xl border bg-card p-5 text-sm sm:grid-cols-[200px_1fr]">
      {rows.map(([term, value]) => (
        <div key={term} className="contents">
          <dt className="font-medium text-muted-foreground">{term}</dt>
          <dd className="min-w-0 break-words">{value}</dd>
        </div>
      ))}
    </dl>
  )
}

export interface SectionTab {
  to: string
  label: string
  permissions?: readonly string[]
}

/** The links between the screens of one admin area; only those the user may open. */
export function SectionTabs({ label, tabs }: { label: string; tabs: readonly SectionTab[] }) {
  const granted = usePermissions()
  const visible = tabs.filter((tab) => hasAnyPermission(granted, tab.permissions))
  if (visible.length < 2) return null
  return (
    <nav aria-label={label} className="overflow-x-auto border-b">
      <ul className="flex min-w-max gap-1">
        {visible.map((tab) => (
          <li key={tab.to}>
            <NavLink
              to={tab.to}
              end
              className={({ isActive }) =>
                cn(
                  '-mb-px inline-flex h-10 items-center border-b-2 px-3 text-sm font-medium whitespace-nowrap',
                  isActive
                    ? 'border-primary text-foreground'
                    : 'border-transparent text-muted-foreground hover:text-foreground',
                )
              }
            >
              {tab.label}
            </NavLink>
          </li>
        ))}
      </ul>
    </nav>
  )
}

export const PAGE_SIZE = 20
