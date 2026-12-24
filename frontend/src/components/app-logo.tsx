import { cn } from '@/lib/utils'

interface AppLogoProps {
  className?: string
  /** Hide the word mark (icon only, e.g. a collapsed sidebar). */
  iconOnly?: boolean
  /** On an ink band (the footer): the accent letters use the aqua that passes contrast there. */
  onInk?: boolean
}

/**
 * EventFlow AI logo: an original mark (three flowing tracks converging on a spark) and the word mark.
 * Decorative when the word mark is shown; the text carries the name.
 */
export function AppLogo({ className, iconOnly = false, onInk = false }: AppLogoProps) {
  return (
    <span className={cn('inline-flex items-center gap-2 font-bold tracking-[-0.03em]', className)}>
      <svg
        viewBox="0 0 32 32"
        className="size-8 shrink-0"
        role={iconOnly ? 'img' : undefined}
        aria-hidden={iconOnly ? undefined : true}
        aria-label={iconOnly ? 'EventFlow AI' : undefined}
      >
        <rect width="32" height="32" rx="8" className="fill-primary" />
        <g className="stroke-primary-foreground">
          <path d="M8 10.5h9.5" strokeWidth="2.6" strokeLinecap="round" />
          <path d="M8 16h12.5" strokeWidth="2.6" strokeLinecap="round" opacity="0.85" />
          <path d="M8 21.5h9.5" strokeWidth="2.6" strokeLinecap="round" opacity="0.7" />
        </g>
        <path
          d="M23.5 8.5l0.9 2.1 2.1 0.9-2.1 0.9-0.9 2.1-0.9-2.1-2.1-0.9 2.1-0.9z"
          className="fill-primary-foreground"
        />
      </svg>
      {iconOnly ? null : (
        <span className="text-lg">
          EventFlow <span className={onInk ? 'text-ink-accent' : 'text-primary'}>AI</span>
        </span>
      )}
    </span>
  )
}
