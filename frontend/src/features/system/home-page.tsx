import { ArrowRight, Bot, Building2, ClipboardCheck, Package, Wallet } from 'lucide-react'
import { Link } from 'react-router-dom'
import { ComingSoon } from '@/components/coming-soon'
import { Button } from '@/components/ui/button'
import { PingStatus } from '@/features/system/ping-status'
import { useAuthStore } from '@/stores/auth-store'

const CAPABILITIES = [
  { icon: Bot, title: 'AI planning', text: 'Agents draft plans and proposals; people review and approve them.' },
  { icon: Building2, title: 'Venues', text: 'Availability, holds and confirmed reservations without double booking.' },
  { icon: Package, title: 'Resources', text: 'Equipment stock, allocations and movements in one place.' },
  { icon: Wallet, title: 'Budgets', text: 'Budgets, expenses and rules checked before anything is approved.' },
  { icon: ClipboardCheck, title: 'Approvals', text: 'Clear approval steps with a full audit trail.' },
] as const

/** Public landing page. The full public site (events, about, contact) is built in Phase 09. */
export function HomePage() {
  const status = useAuthStore((state) => state.status)

  return (
    <div className="flex flex-col">
      <section className="border-b bg-(image:--ai-gradient)">
        <div className="mx-auto flex max-w-(--container-content) flex-col items-start gap-6 px-4 py-16 sm:px-6 lg:py-24">
          <p className="rounded-full bg-background/70 px-3 py-1 text-xs font-medium text-accent-foreground">
            AI-assisted event management
          </p>
          <h1 className="text-display font-bold tracking-tight">EventFlow AI</h1>
          <p className="max-w-2xl text-lg text-muted-foreground">
            Plan events with AI agents that propose venues, resources and budgets, while every decision stays with your
            team.
          </p>
          <nav aria-label="Account" className="flex flex-wrap gap-3">
            {status === 'authenticated' ? (
              <Button asChild size="lg">
                <Link to="/portal">
                  Open my portal
                  <ArrowRight aria-hidden="true" />
                </Link>
              </Button>
            ) : status === 'anonymous' ? (
              <>
                <Button asChild size="lg">
                  <Link to="/register">Create an account</Link>
                </Button>
                <Button asChild size="lg" variant="outline">
                  <Link to="/login">Sign in</Link>
                </Button>
              </>
            ) : null}
          </nav>
          <PingStatus />
        </div>
      </section>

      <section aria-labelledby="capabilities" className="mx-auto w-full max-w-(--container-content) px-4 py-14 sm:px-6">
        <h2 id="capabilities" className="text-2xl font-semibold tracking-tight">
          What the platform covers
        </h2>
        <ul className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {CAPABILITIES.map(({ icon: Icon, title, text }) => (
            <li key={title} className="flex flex-col gap-2 rounded-xl border bg-card p-5 shadow-card">
              <Icon className="size-5 text-primary" aria-hidden="true" />
              <p className="font-medium">{title}</p>
              <p className="text-sm text-muted-foreground">{text}</p>
            </li>
          ))}
        </ul>
        <ComingSoon phase={9} className="mt-10" />
      </section>
    </div>
  )
}
