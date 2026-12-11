import { CheckCircle2 } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { AppLogo } from '@/components/app-logo'
import { ThemeToggle } from '@/components/theme-toggle'

interface AuthLayoutProps {
  title: string
  description?: ReactNode
  children: ReactNode
  footer?: ReactNode
}

const POINTS = [
  'AI agents propose plans; your team approves every decision.',
  'Venues, resources and budgets checked in one workflow.',
  'Every change is recorded in an audit trail.',
] as const

/** Split screen for the sign-in, registration and password pages: the form, and a brand panel on large screens. */
export function AuthLayout({ title, description, children, footer }: AuthLayoutProps) {
  return (
    <div className="grid min-h-svh lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
      <div className="flex flex-col">
        <div className="flex items-center justify-between p-4 sm:p-6">
          <Link to="/" className="rounded-md">
            <AppLogo />
          </Link>
          <ThemeToggle />
        </div>
        <main className="flex flex-1 flex-col items-center justify-center gap-6 px-4 pb-12 sm:px-6">
          <section className="w-full max-w-sm">
            <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
            {description ? <div className="mt-1 text-sm text-muted-foreground">{description}</div> : null}
            <div className="mt-6">{children}</div>
          </section>
          {footer ? <div className="text-sm text-muted-foreground">{footer}</div> : null}
        </main>
      </div>
      <aside
        aria-label="About EventFlow AI"
        className="hidden flex-col justify-between bg-(image:--brand-gradient) p-10 text-white lg:flex"
      >
        <p className="text-sm font-medium tracking-wide text-white/90 uppercase">EventFlow AI</p>
        <div className="flex max-w-md flex-col gap-6">
          <p className="text-3xl leading-tight font-semibold">Plan events with AI. Decide with your team.</p>
          <ul className="flex flex-col gap-3">
            {POINTS.map((point) => (
              <li key={point} className="flex gap-3 text-white/90">
                <CheckCircle2 className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
                {point}
              </li>
            ))}
          </ul>
        </div>
        <p className="text-sm text-white/80">Secure sign-in · Your data stays in EventFlow</p>
      </aside>
    </div>
  )
}
