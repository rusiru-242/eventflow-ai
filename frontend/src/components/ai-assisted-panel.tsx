import { Sparkles } from 'lucide-react'
import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'

/**
 * The note that says an AI is involved and what that means (it proposes, people decide). Flat, aqua-edged, always with
 * a title: colour is never the only signal. The wording is the caller's; this component only styles it.
 */
export function AiAssistedPanel({
  title,
  children,
  className,
}: {
  title: string
  children: ReactNode
  className?: string
}) {
  return (
    <div
      role="note"
      className={cn(
        'flex gap-3 rounded-xl border border-primary/50 bg-tint p-4 text-sm text-tint-foreground',
        className,
      )}
    >
      <Sparkles className="mt-0.5 size-5 shrink-0 text-primary" aria-hidden="true" />
      <div className="flex flex-col gap-1">
        <p className="font-semibold">{title}</p>
        <div>{children}</div>
      </div>
    </div>
  )
}
