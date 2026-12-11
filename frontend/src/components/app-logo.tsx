import { useId } from 'react'
import { cn } from '@/lib/utils'

interface AppLogoProps {
  className?: string
  /** Hide the word mark (icon only, e.g. a collapsed sidebar). */
  iconOnly?: boolean
}

/**
 * EventFlow AI logo: an original mark (three flowing tracks converging on a spark) and the word mark.
 * Decorative when the word mark is shown; the text carries the name.
 */
export function AppLogo({ className, iconOnly = false }: AppLogoProps) {
  const gradientId = useId()
  return (
    <span className={cn('inline-flex items-center gap-2 font-semibold tracking-tight', className)}>
      <svg
        viewBox="0 0 32 32"
        className="size-8 shrink-0"
        role={iconOnly ? 'img' : undefined}
        aria-hidden={iconOnly ? undefined : true}
        aria-label={iconOnly ? 'EventFlow AI' : undefined}
      >
        <defs>
          <linearGradient id={gradientId} x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stopColor="oklch(0.511 0.262 276.966)" />
            <stop offset="100%" stopColor="oklch(0.541 0.281 293.009)" />
          </linearGradient>
        </defs>
        <rect width="32" height="32" rx="8" fill={`url(#${gradientId})`} />
        <path d="M8 10.5h9.5" stroke="white" strokeWidth="2.6" strokeLinecap="round" />
        <path d="M8 16h12.5" stroke="white" strokeWidth="2.6" strokeLinecap="round" opacity="0.85" />
        <path d="M8 21.5h9.5" stroke="white" strokeWidth="2.6" strokeLinecap="round" opacity="0.7" />
        <path d="M23.5 8.5l0.9 2.1 2.1 0.9-2.1 0.9-0.9 2.1-0.9-2.1-2.1-0.9 2.1-0.9z" fill="white" />
      </svg>
      {iconOnly ? null : (
        <span className="text-lg">
          EventFlow <span className="text-primary">AI</span>
        </span>
      )}
    </span>
  )
}
