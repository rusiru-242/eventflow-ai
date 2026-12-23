import type { Page, Route, WebSocketRoute } from '@playwright/test'
import type { components } from '../src/lib/api/schema.d.ts'
import { meFor, type RoleName } from '../src/test/role-permissions.ts'
import { createOrganizerMock, type Reply } from './mock-organizer.ts'
import { createStaffMock } from './mock-staff.ts'
import { aiRunDetailFixture } from '../src/test/ai-fixtures.ts'

export const API_BASE_URL = 'http://localhost:5000'

interface MockOptions {
  role: RoleName
  /** Start with a valid refresh cookie (the silent refresh on page load succeeds). */
  signedIn?: boolean
  /** Published events the public pages list (none by default: an empty catalogue). */
  events?: PublicEvent[]
}

/** Test data for the e2e flows only (never shipped): one open event and one sold out. */
export function e2eEvents(): PublicEvent[] {
  const start = new Date(Date.now() + 14 * 86_400_000)
  start.setUTCHours(13, 30, 0, 0)
  const end = new Date(start.getTime() + 4 * 3_600_000)
  const base = {
    category: { id: 'c1', name: 'Concert', slug: 'concert' },
    startsAt: start.toISOString(),
    endsAt: end.toISOString(),
    timeZone: 'Asia/Colombo',
    visibility: 'Public' as const,
    venueCity: 'Colombo',
  }
  const ticket = (id: string, name: string, price: string, remaining: number) => ({
    id,
    name,
    price,
    currency: 'LKR',
    remaining,
    salesStartsAt: null,
    salesEndsAt: null,
    salesOpen: true,
    soldOut: remaining === 0,
  })
  return [
    {
      ...base,
      id: 'e2e-jazz',
      title: 'Harbour Jazz Night',
      slug: 'harbour-jazz-night',
      description: 'An evening of live jazz by the harbour.',
      ticketTypes: [ticket('tt-general', 'General', '1500.00', 12), ticket('tt-vip', 'VIP', '5000.00', 3)],
    },
    {
      ...base,
      id: 'e2e-gala',
      title: 'Winter Gala',
      slug: 'winter-gala',
      description: 'The sold-out gala of the season.',
      category: { id: 'c2', name: 'Networking', slug: 'networking' },
      ticketTypes: [ticket('tt-gala', 'Standard', '8000.00', 0)],
    },
  ]
}

type Schemas = components['schemas']
type AppNotification = Schemas['NotificationResponse']
type NotificationPreferences = Schemas['NotificationPreferencesResponse']
type PublicEvent = Schemas['PublicEventResponse']
type PublicEventSummary = Schemas['PublicEventSummary']
type Registration = Schemas['RegistrationResponse']
type Ticket = Schemas['TicketResponse']
type WaitlistEntry = Schemas['WaitlistResponse']

const HUB = '/hubs/notifications'
const RS = '\u001e' // SignalR record separator

const ORGANIZERS = ['events.create', 'events.read_own']

/** Who can receive each notification type (the API's NotificationCatalog.Audience); [] = everyone. */
const NOTIFICATION_AUDIENCE: Record<string, readonly string[]> = {
  'event.cancelled': [],
  'registration.cancelled': [],
  'registration.promoted': [],
  'reservation.held': ['reservations.confirm'],
  'reservation.confirmed': ORGANIZERS,
  'reservation.released': ORGANIZERS,
  'reservation.expired': ORGANIZERS,
  'reservation.cancelled': ORGANIZERS,
  'allocation.held': ['allocations.confirm'],
  'allocation.confirmed': ORGANIZERS,
  'allocation.released': ORGANIZERS,
  'allocation.expired': ORGANIZERS,
  'approval.requested': ['approvals.decide_assigned', 'approvals.override'],
  'approval.decided': ORGANIZERS,
  'approval.reminder': ['approvals.decide_assigned', 'approvals.override'],
  'event.scheduled': ORGANIZERS,
}

/**
 * Answers the EventFlow API from the test, like the real one would for a user holding `role`. Anything the
 * app calls that is not listed here gets a 404 ProblemDetails, so a test never reaches a real server.
 *
 * Phase 09 pages call the public events, registration, ticket, notification and dashboard endpoints and the
 * notifications hub (negotiate over HTTP, then the SignalR JSON protocol over a routed WebSocket). The state lives
 * in this function, so a test can register, cancel and see the notification arrive live (`notify` pushes one).
 * Bodies are typed from `src/lib/api/types.ts`.
 */
export async function mockApi(page: Page, options: MockOptions) {
  const { role, signedIn = false } = options
  const state: { signedIn: boolean; token: string | null; issued: number } = { signedIn, token: null, issued: 0 }
  const unexpected: string[] = []
  // A browser that holds a refresh cookie also holds the (non-secret) session hint the app checks before refreshing silently.
  if (signedIn)
    await page.addInitScript(() => {
      localStorage.setItem('eventflow.session-hint', '1')
    })
  const events = options.events ?? []
  const registrations: Registration[] = []
  const tickets: Ticket[] = []
  const waitlist: WaitlistEntry[] = []
  const notifications: AppNotification[] = []
  const sockets: WebSocketRoute[] = []
  let sequence = 0
  const nextId = (prefix: string) => `${prefix}-${String(++sequence)}`
  const unread = () => notifications.filter((n) => !n.readAt).length
  const organizer = createOrganizerMock({ organizerId: meFor(role).id, publicEvents: events, nextId: (p) => nextId(p) })
  const staff = createStaffMock(role)
  const paged = <T>(items: T[], url: URL) => {
    const page = Number(url.searchParams.get('page') ?? '1')
    const pageSize = Number(url.searchParams.get('pageSize') ?? '20')
    return {
      items: items.slice((page - 1) * pageSize, page * pageSize),
      page,
      pageSize,
      totalCount: items.length,
      totalPages: Math.max(1, Math.ceil(items.length / pageSize)),
    }
  }
  const summary = (event: PublicEvent): PublicEventSummary => ({
    id: event.id,
    title: event.title,
    slug: event.slug,
    description: event.description ?? null,
    category: event.category,
    startsAt: event.startsAt,
    endsAt: event.endsAt,
    timeZone: event.timeZone,
    venueCity: event.venueCity ?? null,
    seatsRemaining: event.ticketTypes.reduce((sum, t) => sum + t.remaining, 0),
    priceFrom: event.ticketTypes.map((t) => t.price).sort((a, b) => Number(a) - Number(b))[0] ?? null,
    currency: event.ticketTypes[0]?.currency ?? null,
  })
  const eventRef = (event: PublicEvent) => ({
    id: event.id,
    title: event.title,
    slug: event.slug,
    startsAt: event.startsAt,
    endsAt: event.endsAt,
    timeZone: event.timeZone,
  })
  // Like NotificationCatalog.TypesFor in the API: attendee types for everyone, the others by permission.
  const permissions = new Set<string>(meFor(role).permissions)
  const preferenceTypes = Object.entries(NOTIFICATION_AUDIENCE)
    .filter(([, audience]) => audience.length === 0 || audience.some((p) => permissions.has(p)))
    .map(([type]) => type)
  const preferences: NotificationPreferences = {
    channels: ['InApp', 'Email'],
    types: preferenceTypes,
    items: preferenceTypes.flatMap((type) => [
      { channel: 'InApp' as const, type, enabled: true, isDefault: true },
      {
        channel: 'Email' as const,
        type,
        enabled: type.startsWith('approval.') || type.startsWith('registration.') || type === 'event.cancelled',
        isDefault: true,
      },
    ]),
  }

  const send = (target: string, argument: unknown) => {
    for (const socket of sockets) socket.send(`${JSON.stringify({ type: 1, target, arguments: [argument] })}${RS}`)
  }

  /** The server side of the outbox: a new notification row, pushed live like the API's dispatcher does. */
  const notify = (notification: Omit<AppNotification, 'id' | 'createdAt' | 'readAt' | 'data'>) => {
    const created: AppNotification = {
      ...notification,
      id: nextId('n'),
      data: {},
      createdAt: new Date().toISOString(),
      readAt: null,
    }
    notifications.unshift(created)
    send('notificationCreated', created)
    send('unreadCountChanged', { unread: unread() })
    return created
  }

  // The live hub: the SignalR JSON protocol over a routed WebSocket (handshake, then invocations).
  await page.routeWebSocket(new RegExp(`^ws://localhost:5000${HUB}`), (socket) => {
    const url = new URL(socket.url())
    if (url.searchParams.get('access_token') !== state.token) {
      void socket.close({ code: 1008, reason: 'Unauthorized' })
      return
    }
    socket.onMessage((message) => {
      const text = String(message)
      if (text.includes('"protocol"')) {
        sockets.push(socket)
        socket.send(`{}${RS}`)
      }
    })
    socket.onClose(() => {
      sockets.splice(sockets.indexOf(socket), 1)
    })
  })

  const issueToken = () => {
    state.issued += 1
    state.token = `e2e-access-${String(state.issued)}`
    state.signedIn = true
    return { accessToken: state.token, accessTokenExpiresAt: '2030-01-01T00:15:00Z', tokenType: 'Bearer' }
  }

  await page.route(`${API_BASE_URL}/**`, async (route: Route) => {
    const request = route.request()
    const origin = (await request.headerValue('origin')) ?? ''
    const cors = {
      'Access-Control-Allow-Origin': origin,
      'Access-Control-Allow-Credentials': 'true',
      Vary: 'Origin',
    }
    const json = (status: number, body: unknown, contentType = 'application/json') =>
      route.fulfill({ status, headers: { ...cors, 'Content-Type': contentType }, body: JSON.stringify(body) })
    const problem = (status: number, title: string) =>
      json(status, { type: 'about:blank', title, status }, 'application/problem+json')

    const url = new URL(request.url())
    const path = url.pathname
    const method = request.method()

    if (method === 'OPTIONS') {
      return route.fulfill({
        status: 204,
        headers: {
          ...cors,
          'Access-Control-Allow-Methods': 'GET, POST, PUT, PATCH, DELETE',
          'Access-Control-Allow-Headers':
            'authorization, content-type, idempotency-key, if-match, x-requested-with, x-signalr-user-agent',
        },
      })
    }

    const authorized = state.token !== null && (await request.headerValue('authorization')) === `Bearer ${state.token}`

    switch (`${method} ${path}`) {
      case 'GET /api/v1/ping':
        return json(200, { status: 'ok', version: 'e2e', timestampUtc: new Date().toISOString() })
      case 'POST /api/v1/auth/login':
        return json(200, issueToken())
      case 'POST /api/v1/auth/refresh':
        return state.signedIn ? json(200, issueToken()) : problem(401, 'Unauthorized')
      case 'POST /api/v1/auth/logout':
      case 'POST /api/v1/auth/logout-all':
        state.signedIn = false
        state.token = null
        return route.fulfill({ status: 204, headers: cors })
      case 'GET /api/v1/me':
        return authorized ? json(200, meFor(role)) : problem(401, 'Unauthorized')
      case 'GET /api/v1/event-categories':
        return json(200, [
          { id: 'c1', name: 'Concert', slug: 'concert', isActive: true },
          { id: 'c2', name: 'Networking', slug: 'networking', isActive: true },
        ])
      case 'GET /api/v1/events/public': {
        const q = (url.searchParams.get('q') ?? '').toLowerCase()
        const category = url.searchParams.get('category')
        const matches = events.filter(
          (e) => (!q || e.title.toLowerCase().includes(q)) && (!category || e.category.slug === category),
        )
        return json(200, paged(matches.map(summary), url))
      }
      case 'POST /api/v1/contact':
        return json(202, { status: 'received' })
    }

    const slugMatch = /^\/api\/v1\/events\/public\/([^/]+)$/.exec(path)
    if (method === 'GET' && slugMatch) {
      const event = events.find((e) => e.slug === slugMatch[1])
      return event ? json(200, event) : problem(404, 'The event does not exist.')
    }

    // Everything below needs a signed-in user.
    if (path.startsWith('/api/v1/') || path.startsWith(HUB)) {
      if (!authorized) return problem(401, 'Unauthorized')
    }

    const answered = async (reply: Promise<void>) => {
      await reply
      return true as const
    }
    const replies: Reply = {
      json: (status, body) => answered(json(status, body)),
      problem: (status, title, slug) =>
        answered(
          json(
            status,
            { type: slug ? `urn:eventflow:problems:${slug}` : 'about:blank', title, status },
            'application/problem+json',
          ),
        ),
      noContent: () => answered(route.fulfill({ status: 204, headers: cors })),
      csv: (body, fileName) =>
        answered(
          route.fulfill({
            status: 200,
            headers: {
              ...cors,
              'Access-Control-Expose-Headers': 'Content-Disposition',
              'Content-Type': 'text/csv; charset=utf-8',
              'Content-Disposition': `attachment; filename="${fileName}"`,
            },
            body,
          }),
        ),
    }
    if (await staff.handle(method, path, url, request, replies)) return
    const handled = await organizer.handle(method, path, url, request, replies)
    if (handled) return

    const seat = /^\/api\/v1\/events\/([^/]+)\/(registrations|waitlist)$/.exec(path)
    if (method === 'POST' && seat) {
      const event = events.find((e) => e.id === seat[1])
      const body = request.postDataJSON() as { ticketTypeId: string }
      const ticketType = event?.ticketTypes.find((t) => t.id === body.ticketTypeId)
      if (!event || !ticketType) return problem(404, 'Not Found')
      if (seat[2] === 'registrations') {
        if (registrations.some((r) => r.event.id === event.id && r.status === 'Registered'))
          return json(
            409,
            {
              type: 'urn:eventflow:problems:already-registered',
              title: 'You are already registered for this event.',
              status: 409,
            },
            'application/problem+json',
          )
        if (ticketType.remaining === 0)
          return json(
            409,
            { type: 'urn:eventflow:problems:sold-out', title: 'This ticket type is sold out.', status: 409 },
            'application/problem+json',
          )
        ticketType.remaining -= 1
        ticketType.soldOut = ticketType.remaining === 0
        const registration: Registration = {
          id: nextId('r'),
          event: eventRef(event),
          ticketTypeId: ticketType.id,
          ticketTypeName: ticketType.name,
          status: 'Registered',
          registeredAt: new Date().toISOString(),
          cancelledAt: null,
          ticketId: nextId('k'),
          ticketStatus: 'Valid',
        }
        registrations.unshift(registration)
        tickets.unshift({
          id: registration.ticketId ?? '',
          registrationId: registration.id,
          event: registration.event,
          ticketTypeName: ticketType.name,
          status: 'Valid',
          issuedAt: registration.registeredAt,
        })
        return json(201, registration)
      }
      const entry: WaitlistEntry = {
        id: nextId('w'),
        event: eventRef(event),
        ticketTypeId: ticketType.id,
        ticketTypeName: ticketType.name,
        position: waitlist.length + 1,
        joinedAt: new Date().toISOString(),
        promotedAt: null,
      }
      waitlist.unshift(entry)
      return json(201, entry)
    }

    const cancel = /^\/api\/v1\/registrations\/([^/]+)$/.exec(path)
    if (method === 'DELETE' && cancel) {
      const registration = registrations.find((r) => r.id === cancel[1])
      if (!registration) return problem(404, 'Not Found')
      registration.status = 'Cancelled'
      registration.cancelledAt = new Date().toISOString()
      registration.ticketStatus = 'Cancelled'
      const ticket = tickets.find((t) => t.registrationId === registration.id)
      if (ticket) ticket.status = 'Cancelled'
      notify({
        type: 'registration.cancelled',
        title: `Registration cancelled: ${registration.event.title}`,
        body: `Your registration for ${registration.event.title} has been cancelled.`,
        link: '/app/registrations',
      })
      return route.fulfill({ status: 204, headers: cors })
    }

    const leave = /^\/api\/v1\/waitlist\/([^/]+)$/.exec(path)
    if (method === 'DELETE' && leave) {
      waitlist.splice(
        waitlist.findIndex((w) => w.id === leave[1]),
        1,
      )
      return route.fulfill({ status: 204, headers: cors })
    }

    const qr = /^\/api\/v1\/tickets\/([^/]+)\/qr$/.exec(path)
    if (method === 'GET' && qr) {
      const ticket = tickets.find((t) => t.id === qr[1])
      if (!ticket) return problem(404, 'Not Found')
      return json(200, {
        ticketId: ticket.id,
        eventId: ticket.event.id,
        status: ticket.status,
        payload: `e2e.${ticket.id}.signed`,
      })
    }

    const myTicket = /^\/api\/v1\/me\/tickets\/([^/]+)$/.exec(path)
    if (method === 'GET' && myTicket) {
      const ticket = tickets.find((t) => t.id === myTicket[1])
      return ticket ? json(200, ticket) : problem(404, 'The ticket does not exist.')
    }

    const read = /^\/api\/v1\/notifications\/([^/]+)\/read$/.exec(path)
    if (method === 'POST' && read) {
      const notification = notifications.find((n) => n.id === read[1])
      if (!notification) return problem(404, 'Not Found')
      notification.readAt ??= new Date().toISOString()
      send('unreadCountChanged', { unread: unread() })
      return json(200, notification)
    }

    switch (`${method} ${path}`) {
      case 'POST /hubs/notifications/negotiate':
        return json(200, {
          negotiateVersion: 1,
          connectionId: nextId('c'),
          connectionToken: nextId('ct'),
          availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text', 'Binary'] }],
        })
      case 'GET /api/v1/me/registrations':
        return json(200, paged(registrations, url))
      case 'GET /api/v1/me/tickets':
        return json(200, paged(tickets, url))
      case 'GET /api/v1/me/waitlist':
        return json(200, paged(waitlist, url))
      case 'GET /api/v1/me/dashboard':
        return json(200, {
          upcomingRegistrations: registrations.filter((r) => r.status === 'Registered').length,
          nextRegistrations: registrations.filter((r) => r.status === 'Registered').slice(0, 5),
          validTickets: tickets.filter((t) => t.status === 'Valid').length,
          waitlistEntries: waitlist.length,
          unreadNotifications: unread(),
          recentNotifications: notifications.slice(0, 5),
        })
      case 'GET /api/v1/ai/runs': {
        // One finished demo run; the organizer's own events have none, as without an AI service.
        const eventId = url.searchParams.get('eventId')
        const run = aiRunDetailFixture('e-ai').run
        return json(200, paged(!eventId || eventId === run.eventId ? [run] : [], url))
      }
      case 'GET /api/v1/ai/runs/run-1':
        return json(200, aiRunDetailFixture('e-ai'))
      case 'GET /api/v1/notifications':
        return json(
          200,
          paged(
            url.searchParams.get('unread') === 'true' ? notifications.filter((n) => !n.readAt) : notifications,
            url,
          ),
        )
      case 'GET /api/v1/notifications/unread-count':
        return json(200, { unread: unread() })
      case 'POST /api/v1/notifications/read-all': {
        const marked = unread()
        for (const n of notifications) n.readAt ??= new Date().toISOString()
        send('unreadCountChanged', { unread: 0 })
        return json(200, { marked, unread: 0 })
      }
      case 'GET /api/v1/me/notification-preferences':
        return json(200, preferences)
      default:
        unexpected.push(`${method} ${path}`)
        return problem(404, 'Not Found')
    }
  })

  return { unexpected, notify, liveConnections: () => sockets.length, organizer }
}

/** Collects Content-Security-Policy violations and uncaught errors on the page. */
export function watchProblems(page: Page) {
  const problems: string[] = []
  page.on('console', (message) => {
    if (message.type() === 'error' && /Content Security Policy|Refused to/i.test(message.text())) {
      problems.push(message.text())
    }
  })
  page.on('pageerror', (error) => problems.push(error.message))
  return problems
}

export async function signIn(page: Page, role: RoleName) {
  await page.getByLabel('E-mail').fill(meFor(role).email)
  await page.getByLabel('Password').fill('Correct-Horse-1')
  await page.getByRole('button', { name: 'Sign in' }).click()
}
