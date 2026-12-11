import type { LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'

interface StatCardProps {
  label: string
  /** The figure. Pass real data only; there is no sample value. */
  value: ReactNode
  hint?: ReactNode
  icon?: LucideIcon
  className?: string
}

/** A labelled figure for dashboards. */
export function StatCard({ label, value, hint, icon: Icon, className }: StatCardProps) {
  return (
    <div
      className={cn('flex flex-col gap-2 rounded-xl border bg-card p-5 text-card-foreground shadow-card', className)}
    >
      <div className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
        <span>{label}</span>
        {Icon ? <Icon className="size-4" aria-hidden="true" /> : null}
      </div>
      <div className="text-2xl font-semibold tracking-tight">{value}</div>
      {hint ? <div className="text-xs text-muted-foreground">{hint}</div> : null}
    </div>
  )
}
