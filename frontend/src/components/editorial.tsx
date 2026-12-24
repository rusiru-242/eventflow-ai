import { ArrowUpRight } from 'lucide-react'
import type { ElementType, ReactNode } from 'react'
import { cn } from '@/lib/utils'

type LabelTone = 'default' | 'muted' | 'on-aqua' | 'on-ink'

const LABEL_TONES: Record<LabelTone, string> = {
  default: 'text-primary',
  muted: 'text-muted-foreground',
  'on-aqua': 'text-aqua-muted',
  'on-ink': 'text-ink-accent',
}

/** `[ UPCOMING EVENTS ]`: a small uppercase mono label. The brackets are decoration (CSS content). */
export function SectionLabel({
  children,
  tone = 'default',
  as: Tag = 'p',
  className,
}: {
  children: ReactNode
  tone?: LabelTone
  as?: ElementType
  className?: string
}) {
  return (
    // The brackets are CSS content: they are not in the text that tests, search or screen readers see.
    <Tag
      className={cn(
        "font-mono text-xs font-medium tracking-[0.14em] uppercase before:content-['[_'] after:content-['_]']",
        LABEL_TONES[tone],
        className,
      )}
    >
      {children}
    </Tag>
  )
}

const HEADING_SIZES = {
  xl: 'text-display-xl font-extrabold tracking-[-0.035em]',
  lg: 'text-display-lg font-bold tracking-[-0.03em]',
  md: 'text-3xl font-bold tracking-[-0.025em] sm:text-4xl',
  sm: 'text-2xl font-semibold tracking-[-0.02em]',
} as const

/**
 * A heading in bold sans with one accent phrase in italic serif ("Plan every event *with confidence*"). The accent is part
 * of the heading text, so the accessible name reads as one sentence. Use it once per section.
 */
export function EditorialHeading({
  children,
  accent,
  as: Tag = 'h2',
  size = 'lg',
  breakAccent = false,
  id,
  className,
}: {
  children: ReactNode
  accent?: ReactNode
  as?: 'h1' | 'h2' | 'h3' | 'h4' | 'p'
  size?: keyof typeof HEADING_SIZES
  /** Put the accent on its own line (the design's two-line headings). */
  breakAccent?: boolean
  id?: string
  className?: string
}) {
  return (
    <Tag id={id} className={cn('leading-[1.05] text-balance [overflow-wrap:anywhere]', HEADING_SIZES[size], className)}>
      {children}
      {accent ? (
        <>
          {' '}
          {breakAccent ? <br className="max-sm:hidden" /> : null}
          <em className="font-serif font-medium tracking-[-0.01em] italic">{accent}</em>
        </>
      ) : null}
    </Tag>
  )
}

/** The `↗` affordance of cards and calls to action; nudges up and right when the parent has `group`. */
export function ArrowUpRightIcon({ className }: { className?: string }) {
  return (
    <ArrowUpRight
      aria-hidden="true"
      className={cn(
        'size-4 shrink-0 transition-transform duration-[180ms] ease-editorial group-hover:translate-x-0.5 group-hover:-translate-y-0.5 motion-reduce:transition-none',
        className,
      )}
    />
  )
}
