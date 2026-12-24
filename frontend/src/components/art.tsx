import { cn } from '@/lib/utils'

/**
 * Neutral abstract artwork made of CSS gradients (no photograph, no network request): a deep-teal field with soft aqua
 * rings. Used where the design has a photograph and the API has no image (event cards), and as the landing hero. The
 * hero's real image, when the owner supplies one, replaces `HeroArt` in one place (src/lib/site-config.ts).
 */
export function AbstractArt({
  className,
  variant = 'rings',
}: {
  className?: string
  variant?: 'rings' | 'wave' | 'hero'
}) {
  return (
    <div
      aria-hidden="true"
      className={cn(
        'relative isolate overflow-hidden',
        variant === 'hero' ? 'bg-(image:--hero-gradient)' : 'bg-(image:--brand-gradient)',
        variant === 'rings' || variant === 'hero'
          ? "before:absolute before:-top-1/3 before:-right-1/4 before:size-[85%] before:rounded-full before:border-[1.5rem] before:border-aqua/25 before:content-[''] after:absolute after:-bottom-1/2 after:-left-1/6 after:size-[90%] after:rounded-full after:border-[0.9rem] after:border-aqua/15 after:content-['']"
          : "before:absolute before:inset-x-0 before:bottom-0 before:h-3/5 before:bg-[radial-gradient(120%_100%_at_50%_100%,var(--aqua)_0%,transparent_62%)] before:opacity-40 before:content-[''] after:absolute after:-top-1/4 after:right-0 after:size-3/5 after:rounded-full after:bg-aqua/20 after:blur-2xl after:content-['']",
        className,
      )}
    />
  )
}
