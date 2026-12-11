/** First focusable element: jumps keyboard users past the navigation. */
export function SkipLink() {
  return (
    <a
      href="#main-content"
      className="sr-only z-(--z-toast) rounded-md bg-primary px-4 py-2 text-primary-foreground focus:not-sr-only focus:fixed focus:top-3 focus:left-3"
    >
      Skip to content
    </a>
  )
}
