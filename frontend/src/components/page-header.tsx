import type { ReactNode } from 'react'
import { SectionLabel } from '@/components/editorial'
import { cn } from '@/lib/utils'

interface PageHeaderProps {
  title: string
  description?: ReactNode
  /** A small uppercase label above the title, shown as `[ LABEL ]` (the portal pages' section label). */
  label?: string
  /** Breadcrumbs shown above the title (the portal top bar shows them too on large screens). */
  breadcrumbs?: ReactNode
  actions?: ReactNode
  className?: string
}

/** Page title block: optional breadcrumbs, the h1, a description and actions aligned to the right. */
export function PageHeader({ title, label, description, breadcrumbs, actions, className }: PageHeaderProps) {
  return (
    <header className={cn('flex flex-col gap-3', className)}>
      {breadcrumbs}
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div className="flex min-w-0 flex-col gap-1">
          {label ? <SectionLabel>{label}</SectionLabel> : null}
          <h1 className="text-2xl font-bold tracking-[-0.03em] sm:text-3xl">{title}</h1>
          {description ? <div className="text-sm text-muted-foreground">{description}</div> : null}
        </div>
        {actions ? <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div> : null}
      </div>
    </header>
  )
}
