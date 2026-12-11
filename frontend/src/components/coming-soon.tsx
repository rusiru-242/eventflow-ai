import { Construction, Sparkles } from 'lucide-react'
import { phaseLabel, type PhaseNumber } from '@/app/phases'
import { cn } from '@/lib/utils'

interface ComingSoonProps {
  phase: PhaseNumber
  /** The phase that adds AI assistance to this page, if any. */
  aiPhase?: PhaseNumber | undefined
  className?: string
}

/**
 * The honest placeholder for every page that is not built yet: it says which phase builds it. No sample data.
 */
export function ComingSoon({ phase, aiPhase, className }: ComingSoonProps) {
  return (
    <section
      aria-label="Not built yet"
      className={cn(
        'flex flex-col items-center gap-4 rounded-xl border border-dashed bg-card px-6 py-14 text-center',
        className,
      )}
    >
      <span className="flex size-12 items-center justify-center rounded-full bg-accent text-accent-foreground">
        <Construction className="size-6" aria-hidden="true" />
      </span>
      <div className="flex max-w-lg flex-col gap-2">
        <p className="text-lg font-medium">This page is built in {phaseLabel(phase)}</p>
        <p className="text-sm text-muted-foreground">
          The navigation, permissions and layout are already in place. The content arrives with that phase.
        </p>
        {aiPhase ? (
          <p className="mx-auto mt-1 inline-flex items-center gap-1.5 rounded-full bg-status-ai px-3 py-1 text-xs font-medium text-status-ai-foreground">
            <Sparkles className="size-3.5" aria-hidden="true" />
            AI assistance arrives in {phaseLabel(aiPhase)}
          </p>
        ) : null}
      </div>
    </section>
  )
}
