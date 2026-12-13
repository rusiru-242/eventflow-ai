import { Bot, Building2, CalendarCheck, ClipboardCheck, Package, QrCode, Bell, ShieldCheck, Wallet } from 'lucide-react'
import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/page-header'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { usePageMeta } from '@/lib/seo'

function PublicPage({ children }: { children: React.ReactNode }) {
  return <div className="mx-auto flex max-w-(--container-content) flex-col gap-8 px-4 py-10 sm:px-6">{children}</div>
}

/** What works today, and what is still being built: the AI agents arrive in Phases 13–17. */
const FEATURES = [
  {
    icon: CalendarCheck,
    title: 'Registration and waitlists',
    text: 'Register for published events, join a waitlist when a ticket type sells out and get the seat automatically when one opens.',
    available: true,
  },
  {
    icon: QrCode,
    title: 'Tickets with QR codes',
    text: 'Every registration gets a signed ticket. The QR code is drawn on your device; staff scan it at the door.',
    available: true,
  },
  {
    icon: Bell,
    title: 'Live notifications',
    text: 'In-app notifications arrive the moment something changes, with e-mail for the important ones. You choose which.',
    available: true,
  },
  {
    icon: Building2,
    title: 'Venues without double booking',
    text: 'Holds, confirmations and availability for every venue, checked in the database so two events never share a room.',
    available: true,
  },
  {
    icon: Package,
    title: 'Equipment and resources',
    text: 'Stock, allocations and movements of equipment, with shortage warnings before an event is approved.',
    available: true,
  },
  {
    icon: Wallet,
    title: 'Budgets and rules',
    text: 'Budgets, expenses and budget rules evaluated before an event goes to approval.',
    available: true,
  },
  {
    icon: ClipboardCheck,
    title: 'Approvals',
    text: 'Approval policies route each event to the right reviewers, with reminders and a full audit trail.',
    available: true,
  },
  {
    icon: Bot,
    title: 'AI planning agents',
    text: 'Agents that draft event plans and propose venues, resources and budgets. People review and approve every proposal.',
    available: false,
  },
] as const

export function FeaturesPage() {
  usePageMeta({
    title: 'Features',
    description:
      'What EventFlow AI does today (registration, tickets, venues, resources, budgets, approvals) and what comes next.',
  })
  return (
    <PublicPage>
      <PageHeader
        title="Features"
        description="Everything below marked Available works today. The AI agents are still being built."
      />
      <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        {FEATURES.map(({ icon: Icon, title, text, available }) => (
          <li key={title} className="flex flex-col gap-3 rounded-xl border bg-card p-5 shadow-card">
            <div className="flex items-center justify-between gap-2">
              <Icon className="size-5 text-primary" aria-hidden="true" />
              {available ? (
                <Badge variant="secondary">Available</Badge>
              ) : (
                <Badge variant="outline">Coming in Phases 13–17</Badge>
              )}
            </div>
            <h2 className="font-semibold">{title}</h2>
            <p className="text-sm text-muted-foreground">{text}</p>
          </li>
        ))}
      </ul>
    </PublicPage>
  )
}

export function AboutPage() {
  usePageMeta({
    title: 'About',
    description: 'EventFlow AI is an event management platform where AI agents propose and people decide.',
  })
  return (
    <PublicPage>
      <PageHeader title="About EventFlow AI" />
      <div className="grid gap-8 lg:grid-cols-[2fr_1fr]">
        <div className="flex max-w-prose flex-col gap-4 text-muted-foreground">
          <p>
            EventFlow AI helps teams run events from the first idea to the last check-in: venues, equipment, budgets,
            approvals, registration and tickets, in one place.
          </p>
          <p>
            The platform is being built in phases. Registration, tickets, venues, resources, budgets and approvals work
            today. AI agents that draft plans and propose venues, resources and budgets arrive in Phases 13 to 17.
          </p>
          <p>
            One rule does not change when they do: agents only propose. Every booking, approval and change still needs a
            person to approve it, and the server checks every rule before anything is saved.
          </p>
        </div>
        <aside className="flex h-fit flex-col gap-3 rounded-xl border bg-card p-5 shadow-card">
          <ShieldCheck className="size-5 text-primary" aria-hidden="true" />
          <h2 className="font-semibold">Your data</h2>
          <p className="text-sm text-muted-foreground">
            Only the EventFlow API reads and writes the database. Access tokens stay in memory, and permissions are
            checked on the server for every request.
          </p>
          <Button asChild variant="outline" className="mt-2 self-start">
            <Link to="/contact">Contact us</Link>
          </Button>
        </aside>
      </div>
    </PublicPage>
  )
}
