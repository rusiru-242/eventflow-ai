import {
  CircleCheck,
  CircleDashed,
  CircleDot,
  CircleX,
  Info,
  Sparkles,
  TriangleAlert,
  type LucideIcon,
} from 'lucide-react'
import { statusLabel, statusTone, type StatusDomain, type StatusTone, type StatusValue } from '@/lib/statuses'
import { cn } from '@/lib/utils'

const TONE_STYLES: Record<StatusTone, { className: string; icon: LucideIcon }> = {
  neutral: { className: 'bg-status-neutral text-status-neutral-foreground', icon: CircleDashed },
  info: { className: 'bg-status-info text-status-info-foreground', icon: Info },
  progress: { className: 'bg-status-progress text-status-progress-foreground', icon: CircleDot },
  ai: { className: 'bg-status-ai text-status-ai-foreground', icon: Sparkles },
  success: { className: 'bg-status-success text-status-success-foreground', icon: CircleCheck },
  warning: { className: 'bg-status-warning text-status-warning-foreground', icon: TriangleAlert },
  danger: { className: 'bg-status-danger text-status-danger-foreground', icon: CircleX },
}

interface StatusBadgeProps<D extends StatusDomain> {
  domain: D
  status: StatusValue<D>
  className?: string
}

/** A status shown the same way everywhere: tone colour + icon + text (never colour alone). */
export function StatusBadge<D extends StatusDomain>({ domain, status, className }: StatusBadgeProps<D>) {
  const tone = statusTone(domain, status)
  const { className: toneClass, icon: Icon } = TONE_STYLES[tone]
  return (
    <span
      data-tone={tone}
      className={cn(
        'inline-flex w-fit shrink-0 items-center gap-1 rounded-full px-2.5 py-0.5 font-mono text-xs font-medium tracking-wide whitespace-nowrap uppercase',
        toneClass,
        className,
      )}
    >
      <Icon className="size-3.5" aria-hidden="true" />
      {statusLabel(status)}
    </span>
  )
}
