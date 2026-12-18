import type { Request } from '@playwright/test'
import type { components } from '../src/lib/api/schema.d.ts'

type Schemas = components['schemas']
type EventResponse = Schemas['EventResponse']
type EventStatus = Schemas['EventStatus']
type TicketType = Schemas['TicketTypeResponse']
type Reservation = Schemas['ReservationResponse']
type Allocation = Schemas['AllocationResponse']
type Budget = Schemas['BudgetResponse']
type BudgetItem = Schemas['BudgetItemResponse']
type EventApproval = Schemas['EventApprovalResponse']
type EventRequest = Schemas['EventRequestResponse']
type Readiness = Schemas['ReadinessResponse']
type ReadinessItem = Schemas['ReadinessItem']
type PublicEvent = Schemas['PublicEventResponse']
type VenueSummary = Schemas['VenueSummary']
type EquipmentSummary = Schemas['EquipmentSummary']
type EventHistoryEntry = Schemas['EventHistoryEntry']

/** How mockApi answers: a JSON body, a problem, 204 or a CSV file. Each resolves to true (answered). */
export interface Reply {
  json: (status: number, body: unknown) => Promise<true>
  problem: (status: number, title: string, slug?: string) => Promise<true>
  noContent: () => Promise<true>
  csv: (body: string, fileName: string) => Promise<true>
}

const CURRENCY = 'LKR'
const CATEGORY = { id: 'c1', name: 'Concert', slug: 'concert' }
const PLANNING: EventStatus[] = ['Draft', 'ChangesRequested', 'PlanningFailed']

/** Test data for the e2e organizer flows only (never shipped): one venue and two equipment items. */
const VENUE: VenueSummary = {
  id: 'v-harbour',
  name: 'Harbour Hall',
  slug: 'harbour-hall',
  city: 'Colombo',
  country: 'LK',
  capacity: 400,
  hourlyRate: '15000.00',
  dailyRate: null,
  currency: CURRENCY,
  timeZone: 'Asia/Colombo',
  isActive: true,
  managerId: null,
  featureCodes: ['projector', 'wheelchair-access'],
}

const EQUIPMENT: EquipmentSummary[] = [
  {
    id: 'q-mic',
    categoryId: 'qc-audio',
    categoryName: 'Audio',
    name: 'Wireless microphone',
    sku: 'MIC-01',
    unitOfMeasure: 'unit',
    totalQuantity: 10,
    capacity: 10,
    dailyRate: '2500.00',
    currency: CURRENCY,
    isSerialized: false,
    isActive: true,
  },
  {
    id: 'q-proj',
    categoryId: 'qc-video',
    categoryName: 'Video',
    name: 'Projector',
    sku: 'PRJ-01',
    unitOfMeasure: 'unit',
    totalQuantity: 2,
    capacity: 2,
    dailyRate: '8000.00',
    currency: CURRENCY,
    isSerialized: false,
    isActive: true,
  },
]

const money = (value: number) => value.toFixed(2)
const hours = (from: string, to: string) => Math.max(1, Math.ceil((Date.parse(to) - Date.parse(from)) / 3_600_000))

interface OrganizerEvent {
  event: EventResponse
  ticketTypes: TicketType[]
  reservations: Reservation[]
  allocations: Allocation[]
  budget: Budget | null
  approvals: EventApproval[]
  requests: EventRequest[]
  /** Need keys of the equipment list that were held through the list (only the demo chair line). */
  resourceHolds: Set<string>
  history: EventHistoryEntry[]
}

/**
 * The organizer side of the mocked API: events the signed-in organizer creates, their ticket types, venue hold,
 * equipment, budget, approval request and planning requests, kept in memory like the real API would store them.
 * Readiness is computed from that state with the same items and rules as EventReadinessService. AI workflows and
 * proposals answer 501 ai-not-enabled, as the API does until Phase 17.
 *
 * `approve(eventId)` plays the approver, venue manager and resource manager (other people in other sessions).
 */
export function createOrganizerMock(options: {
  organizerId: string
  publicEvents: PublicEvent[]
  nextId: (p: string) => string
}) {
  const { organizerId, publicEvents, nextId } = options
  const store = new Map<string, OrganizerEvent>()
  let version = 100

  const touch = (o: OrganizerEvent) => {
    version += 1
    o.event.version = String(version)
    o.event.updatedAt = new Date().toISOString()
  }

  const setStatus = (o: OrganizerEvent, to: EventStatus, reason: string | null = null) => {
    o.history.push({
      fromStatus: o.event.status,
      toStatus: to,
      changedBy: organizerId,
      reason,
      changedAt: new Date().toISOString(),
    })
    o.event.status = to
    o.event.availableTransitions =
      to === 'Scheduled' ? ['Published', 'Cancelled'] : to === 'Published' ? ['Completed', 'Cancelled'] : ['Cancelled']
    touch(o)
  }

  /** The rule-based budget check of the mock budget: the one total rule, and a "reduce the first line" fix when it fails. */
  const budgetCheckBody = (eventId: string, budget: Budget) => {
    const result = budget.evaluation.results.at(0)
    const failed = result ? !result.passed : false
    const item = budget.items.at(0)
    const reduced = item ? Math.max(1, Math.ceil(item.quantity * 0.75)) : 0
    const after = item ? Number(budget.planned) - Number(item.amount) + reduced * Number(item.unitCost) : 0
    return {
      eventId,
      provenance: 'rule_based',
      currency: CURRENCY,
      total: budget.planned,
      limit: budget.totalLimit,
      hasBlockingFailures: budget.evaluation.hasBlockingFailures,
      warningCount: 0,
      rules: budget.evaluation.results.map((r) => ({
        ...r,
        explanation: r.passed ? '' : 'The planned total is above the limit, so this blocking rule is not met.',
        explanationSource: 'template',
      })),
      fixes:
        failed && item
          ? [
              {
                fix: {
                  id: `reduce_quantity:${item.id}`,
                  kind: 'reduce_quantity',
                  title: `Reduce “${item.description}” from ${String(item.quantity)} to ${String(reduced)}`,
                  itemId: item.id,
                  category: item.category,
                  description: item.description,
                  newQuantity: String(reduced),
                  unitCost: item.unitCost,
                  newAmount: money(reduced * Number(item.unitCost)),
                  effect: {
                    totalBefore: budget.planned,
                    totalAfter: money(after),
                    delta: money(after - Number(budget.planned)),
                    failingBefore: 1,
                    failingAfter: after > Number(budget.totalLimit) ? 1 : 0,
                    ruleChanges: [
                      {
                        ruleCode: 'within-limit',
                        passedBefore: false,
                        passedAfter: after <= Number(budget.totalLimit),
                      },
                    ],
                  },
                },
                rank: 1,
                recommended: true,
                reason: null,
                tradeOff: null,
                recommendedBy: 'rules',
              },
            ]
          : [],
      risks: [],
      note: null,
      approval: {
        policyFound: true,
        policyName: 'Standard proposal',
        minApprovals: 1,
        requiredRole: 'Approver',
        note: 'One approval is needed.',
      },
      context: { planTotal: null, venueHolds: null, equipmentHolds: null, lineCount: budget.items.length },
      ai: { state: 'not_enabled', runId: null, proposalId: null, message: null },
      stale: false,
      fingerprint: `fp-${budget.planned}`,
      computedAt: new Date().toISOString(),
      authority:
        'The deterministic rule results above are the only compliance verdict. AI text explains them; it cannot change them.',
    }
  }

  /** The guided setup with AI switched off: every stage not started, the checkpoints read from the mock's own state. */
  const workflowBody = (eventId: string) => {
    const o = store.get(eventId)
    const held = Boolean(o && activeReservation(o))
    const stage = (kind: string, title: string, link: string) => ({
      kind,
      title,
      status: 'not_started',
      provenance: kind === 'planning' ? null : 'rule_based',
      runId: null,
      proposalId: null,
      queuedAt: null,
      startedAt: null,
      finishedAt: null,
      attempts: 0,
      progress: 0,
      message: null,
      link: `/organizer/events/${eventId}/${link}`,
    })
    return {
      eventId,
      aiEnabled: false,
      stages: [
        stage('planning', 'Plan', 'planning'),
        stage('venue_search', 'Venue shortlist', 'find-venue'),
        stage('resource_search', 'Equipment list', 'find-equipment'),
        stage('budget_check', 'Budget check', 'budget-check'),
      ],
      checkpoints: [
        {
          key: 'plan_accepted',
          title: 'You accept a plan',
          done: false,
          detail: 'Review the AI plan and accept or reject it yourself.',
        },
        {
          key: 'venue_held',
          title: 'You hold a venue',
          done: held,
          detail: held ? 'A venue is held or confirmed.' : 'Choose a venue from the shortlist and request the hold.',
        },
        {
          key: 'equipment_requested',
          title: 'You request equipment',
          done: false,
          detail: 'Request holds for the equipment list.',
        },
        {
          key: 'budget_reviewed',
          title: 'You review the budget check',
          done: false,
          detail: 'Review the rules and apply fixes yourself.',
        },
      ],
      quota: { used: 0, cap: 12, remaining: 12, windowHours: 24 },
      nextAction: null,
      hasActiveRuns: false,
      note: 'Every stage is optional and every step needs you.',
    }
  }

  const activeReservation = (o: OrganizerEvent) =>
    o.reservations.find((r) => r.status === 'Held' || r.status === 'Confirmed')

  const budgetBody = (o: OrganizerEvent): Budget | null => {
    const budget = o.budget
    if (!budget) return null
    const planned = budget.items.reduce((sum, item) => sum + Number(item.amount), 0)
    const limit = Number(budget.totalLimit)
    const over = planned > limit
    const evaluation = {
      total: money(planned),
      limit: budget.totalLimit,
      currency: CURRENCY,
      hasBlockingFailures: over,
      warningCount: 0,
      results: [
        {
          ruleCode: 'within-limit',
          ruleName: 'Within the limit',
          ruleType: 'TotalWithinLimit' as const,
          severity: 'Blocking' as const,
          passed: !over,
          message: over ? 'The planned total is above the limit.' : 'The planned total is within the limit.',
          details: {},
        },
      ],
      evaluatedAt: new Date().toISOString(),
    }
    return {
      ...budget,
      planned: money(planned),
      remaining: money(limit - planned),
      variance: money(-planned),
      evaluation,
    }
  }

  const facts = (o: OrganizerEvent) => {
    const e = o.event
    const reservation = activeReservation(o)
    const budget = budgetBody(o)
    return {
      dates: Boolean(e.startsAt && e.endsAt),
      reserved: Boolean(reservation),
      confirmed: reservation?.status === 'Confirmed',
      allocationsConfirmed: o.allocations.filter((a) => a.status === 'Held').length === 0,
      budget: Boolean(budget && budget.items.length > 0),
      budgetOk: Boolean(budget && !budget.evaluation.hasBlockingFailures),
      tickets: o.ticketTypes.length > 0,
      reservation,
    }
  }

  const readiness = (o: OrganizerEvent): Readiness => {
    const e = o.event
    const f = facts(o)
    const base = `/organizer/events/${e.id}`
    const item = (
      key: string,
      label: string,
      ok: boolean,
      detail: string,
      link: string,
      requiredFor: string[],
      expiresAt: string | null = null,
    ): ReadinessItem => ({
      key,
      label,
      ok,
      detail,
      link,
      requiredFor,
      expiresAt,
    })
    const items = [
      item(
        'dates',
        'Start and end time',
        f.dates,
        f.dates ? 'The event has a start and an end.' : 'Set the start and end time.',
        base,
        ['submit'],
      ),
      item(
        'venue-reservation',
        'Venue reservation',
        f.reserved,
        f.reservation ? `${f.reservation.venueName} (${f.reservation.status}).` : 'Reserve a venue for the event.',
        `${base}/venues`,
        ['submit'],
        f.reservation?.status === 'Held' ? (f.reservation.holdExpiresAt ?? null) : null,
      ),
      item(
        'venue-confirmed',
        'Venue confirmed',
        f.confirmed,
        f.confirmed ? 'The venue manager confirmed the reservation.' : 'Waiting for the venue manager to confirm.',
        `${base}/venues`,
        ['schedule'],
      ),
      item(
        'allocations',
        'Equipment confirmed',
        f.allocationsConfirmed,
        f.allocationsConfirmed
          ? 'All equipment is confirmed (or none is needed).'
          : 'Waiting for the resource manager to confirm the equipment.',
        `${base}/resources`,
        ['schedule'],
      ),
      item(
        'budget',
        'Budget with items',
        f.budget,
        f.budget ? 'The budget has items.' : 'Create a budget and add at least one item.',
        `${base}/budget`,
        ['submit'],
      ),
      item(
        'budget-rules',
        'Budget rules',
        f.budgetOk,
        f.budgetOk ? 'No blocking budget rule fails.' : 'A blocking budget rule fails.',
        `${base}/budget`,
        ['submit', 'schedule'],
      ),
      item(
        'approval',
        'Approval',
        ['Approved', 'Scheduled', 'Published', 'Completed'].includes(e.status),
        e.status === 'UnderReview' ? 'Waiting for the approvers.' : 'Submit the event for approval.',
        `${base}/approvals`,
        ['schedule'],
      ),
      item(
        'ticket-types',
        'Ticket types',
        f.tickets,
        f.tickets ? 'The event has ticket types.' : 'Add at least one ticket type.',
        `${base}/tickets`,
        ['publish'],
      ),
    ]
    const actions: Readiness['actions'] = []
    const add = (action: string, reasons: string[]) => actions.push({ action, allowed: reasons.length === 0, reasons })
    if (PLANNING.includes(e.status)) {
      add('edit', [])
      add(
        'submit',
        items.filter((i) => i.requiredFor.includes('submit') && !i.ok).map((i) => i.detail),
      )
    }
    if (e.status === 'Approved')
      add(
        'schedule',
        items.filter((i) => i.requiredFor.includes('schedule') && !i.ok).map((i) => i.detail),
      )
    if (e.status === 'Scheduled') add('publish', f.tickets ? [] : ['Add at least one ticket type.'])
    if (e.status === 'Published')
      add('complete', Date.parse(e.endsAt ?? '') < Date.now() ? [] : ['The event has not ended yet.'])
    if (!['Completed', 'Cancelled', 'Rejected'].includes(e.status)) add('cancel', [])
    if (e.status === 'Draft') add('delete', [])
    return {
      eventId: e.id,
      status: e.status,
      actions,
      items,
      warnings: [],
      evaluatedAt: new Date().toISOString(),
      timeZone: 'Asia/Colombo',
      version: e.version,
    }
  }

  const publish = (o: OrganizerEvent) => {
    const e = o.event
    publicEvents.push({
      id: e.id,
      title: e.title,
      slug: e.slug,
      description: e.description ?? null,
      category: e.category,
      startsAt: e.startsAt ?? '',
      endsAt: e.endsAt ?? '',
      timeZone: e.timeZone,
      visibility: e.visibility,
      venueCity: VENUE.city,
      ticketTypes: o.ticketTypes.map((t) => ({
        id: t.id,
        name: t.name,
        price: t.price,
        currency: t.currency,
        remaining: t.remaining,
        salesStartsAt: null,
        salesEndsAt: null,
        salesOpen: true,
        soldOut: t.remaining === 0,
      })),
    })
  }

  const dashboard = () => {
    const all = [...store.values()]
    const counts = new Map<EventStatus, number>()
    for (const o of all) counts.set(o.event.status, (counts.get(o.event.status) ?? 0) + 1)
    const upcoming = all
      .filter(
        (o) =>
          o.event.startsAt &&
          Date.parse(o.event.startsAt) > Date.now() &&
          !['Cancelled', 'Completed'].includes(o.event.status),
      )
      .map((o) => ({
        id: o.event.id,
        title: o.event.title,
        slug: o.event.slug,
        status: o.event.status,
        startsAt: o.event.startsAt ?? null,
        endsAt: o.event.endsAt ?? null,
        timeZone: o.event.timeZone,
        registered: 0,
        capacity: o.ticketTypes.reduce((sum, t) => sum + t.capacity, 0),
      }))
    const pendingActions = all.flatMap((o) => {
      const link = `/organizer/events/${o.event.id}`
      if (o.event.status === 'UnderReview')
        return [
          {
            kind: 'awaiting-approval',
            eventId: o.event.id,
            eventTitle: o.event.title,
            message: 'Waiting for the approvers.',
            dueAt: null,
            link: `${link}/approvals`,
          },
        ]
      if (o.event.status === 'Approved')
        return [
          {
            kind: 'ready-to-schedule',
            eventId: o.event.id,
            eventTitle: o.event.title,
            message: 'Approved: schedule it.',
            dueAt: null,
            link,
          },
        ]
      if (o.event.status === 'Scheduled')
        return [
          {
            kind: 'ready-to-publish',
            eventId: o.event.id,
            eventTitle: o.event.title,
            message: 'Scheduled: publish it.',
            dueAt: null,
            link,
          },
        ]
      return []
    })
    return {
      totalEvents: all.length,
      eventsByStatus: [...counts].map(([status, count]) => ({ status, count })),
      upcoming,
      pendingActions,
      registrations: { registered: 0, checkedIn: 0, byEvent: upcoming.filter((u) => u.capacity > 0) },
      generatedAt: new Date().toISOString(),
    }
  }

  const ifMatches = async (request: Request, o: OrganizerEvent) => {
    const header = await request.headerValue('if-match')
    return header === null || header === `"${o.event.version}"`
  }

  /** Answers an organizer endpoint (true), or returns undefined so mockApi carries on. */
  async function handle(
    method: string,
    path: string,
    url: URL,
    request: Request,
    reply: Reply,
  ): Promise<true | undefined> {
    if (method === 'GET' && path === '/api/v1/organizer/dashboard') return reply.json(200, dashboard())

    if (method === 'GET' && path === '/api/v1/events/mine') {
      const status = url.searchParams.get('status')
      const items = [...store.values()]
        .map((o) => o.event)
        .filter((e) => !status || e.status === status)
        .reverse()
        .map((e) => ({
          id: e.id,
          title: e.title,
          slug: e.slug,
          status: e.status,
          category: e.category,
          startsAt: e.startsAt ?? null,
          endsAt: e.endsAt ?? null,
          timeZone: e.timeZone,
          visibility: e.visibility,
          updatedAt: e.updatedAt,
        }))
      return reply.json(200, { items, page: 1, pageSize: 20, totalCount: items.length, totalPages: 1 })
    }

    if (method === 'POST' && path === '/api/v1/events') {
      const input = request.postDataJSON() as Schemas['EventInput']
      const id = nextId('ev')
      const now = new Date().toISOString()
      const event: EventResponse = {
        id,
        title: input.title,
        slug: input.title
          .toLowerCase()
          .replace(/[^a-z0-9]+/g, '-')
          .replace(/^-|-$/g, ''),
        description: input.description ?? null,
        status: 'Draft',
        category: CATEGORY,
        organizerId,
        startsAt: input.startsAt ?? null,
        endsAt: input.endsAt ?? null,
        timeZone: input.timeZone ?? 'UTC',
        expectedAttendance: input.expectedAttendance ?? 0,
        visibility: input.visibility ?? 'Public',
        publishedAt: null,
        cancelledAt: null,
        cancellationReason: null,
        createdAt: now,
        updatedAt: now,
        availableTransitions: ['Cancelled'],
        version: String(++version),
      }
      store.set(id, {
        event,
        ticketTypes: [],
        reservations: [],
        allocations: [],
        budget: null,
        approvals: [],
        requests: [],
        resourceHolds: new Set<string>(),
        history: [{ toStatus: 'Draft', changedBy: organizerId, reason: null, changedAt: now }],
      })
      return reply.json(201, event)
    }

    if (method === 'GET' && path === '/api/v1/venues/search') {
      const min = Number(url.searchParams.get('minCapacity') ?? '0')
      const from = url.searchParams.get('from') ?? ''
      const to = url.searchParams.get('to') ?? ''
      const items =
        VENUE.capacity >= min
          ? [
              {
                venue: VENUE,
                price: {
                  amount: money(hours(from, to) * Number(VENUE.hourlyRate)),
                  currency: CURRENCY,
                  hours: hours(from, to),
                  days: 1,
                  basis: 'Hourly',
                },
              },
            ]
          : []
      return reply.json(200, { items, page: 1, pageSize: 10, totalCount: items.length, totalPages: 1 })
    }

    if (method === 'GET' && path === '/api/v1/equipment') {
      return reply.json(200, { items: EQUIPMENT, page: 1, pageSize: 50, totalCount: EQUIPMENT.length, totalPages: 1 })
    }

    if (method === 'GET' && path === '/api/v1/equipment/availability') {
      const items = (url.searchParams.get('items') ?? '')
        .split(',')
        .filter(Boolean)
        .map((pair) => {
          const [id, qty] = pair.split(':')
          const equipment = EQUIPMENT.find((q) => q.id === id)
          const requested = Number(qty)
          const capacity = equipment?.capacity ?? 0
          return {
            equipmentId: id,
            name: equipment?.name ?? '',
            requested,
            capacity,
            peakDemand: 0,
            available: capacity,
            fits: requested <= capacity,
          }
        })
      return reply.json(200, {
        from: url.searchParams.get('from'),
        to: url.searchParams.get('to'),
        fits: items.every((i) => i.fits),
        items,
      })
    }

    if (/^\/api\/v1\/(ai\/workflows|proposals)\//.test(path)) {
      return reply.problem(501, 'AI planning is not enabled yet.', 'ai-not-enabled')
    }

    const match = /^\/api\/v1\/events\/([^/]+)(?:\/(.+))?$/.exec(path)
    const o = match?.[1] ? store.get(match[1]) : undefined
    if (!match || !o) return undefined
    const sub = (match[2] as string | undefined) ?? ''
    const e = o.event

    switch (`${method} ${sub}`) {
      case 'GET ':
        return reply.json(200, e)
      case 'PUT ': {
        if (!(await ifMatches(request, o)))
          return reply.problem(412, 'The event has changed since you read it.', 'precondition-failed')
        const input = request.postDataJSON() as Schemas['EventInput']
        Object.assign(e, {
          title: input.title,
          description: input.description ?? null,
          startsAt: input.startsAt ?? null,
          endsAt: input.endsAt ?? null,
          timeZone: input.timeZone ?? e.timeZone,
          expectedAttendance: input.expectedAttendance ?? e.expectedAttendance,
          visibility: input.visibility ?? e.visibility,
        })
        touch(o)
        return reply.json(200, e)
      }
      case 'DELETE ':
        store.delete(e.id)
        return reply.noContent()
      case 'GET readiness':
        return reply.json(200, readiness(o))
      case 'GET history':
        return reply.json(200, o.history)
      case 'GET ticket-types':
        return reply.json(200, o.ticketTypes)
      case 'POST ticket-types': {
        const input = request.postDataJSON() as Schemas['TicketTypeInput']
        const ticket: TicketType = {
          id: nextId('tt'),
          eventId: e.id,
          name: input.name,
          price: money(Number(input.price)),
          currency: CURRENCY,
          capacity: input.capacity,
          sold: 0,
          remaining: input.capacity,
          salesStartsAt: null,
          salesEndsAt: null,
          version: String(++version),
        }
        o.ticketTypes.push(ticket)
        return reply.json(201, ticket)
      }
      case 'GET reservations':
        return reply.json(200, o.reservations)
      case 'POST reservations': {
        const input = request.postDataJSON() as { venueId: string; from: string; to: string }
        const reservation: Reservation = {
          id: nextId('res'),
          eventId: e.id,
          venueId: input.venueId,
          venueName: VENUE.name,
          from: input.from,
          to: input.to,
          status: 'Held',
          holdExpiresAt: new Date(Date.now() + 72 * 3_600_000).toISOString(),
          price: money(hours(input.from, input.to) * Number(VENUE.hourlyRate)),
          currency: CURRENCY,
          confirmedAt: null,
          confirmedBy: null,
          createdAt: new Date().toISOString(),
          updatedAt: new Date().toISOString(),
        }
        o.reservations.push(reservation)
        return reply.json(201, reservation)
      }
      case 'GET allocations':
        return reply.json(200, o.allocations)
      case 'POST allocations': {
        const input = request.postDataJSON() as {
          items: { equipmentId: string; quantity: number }[]
          from: string
          to: string
        }
        const created = input.items.map((line): Allocation => {
          const equipment = EQUIPMENT.find((q) => q.id === line.equipmentId) ?? EQUIPMENT[0]
          const amount = Number(equipment.dailyRate) * line.quantity
          return {
            id: nextId('al'),
            eventId: e.id,
            equipmentId: equipment.id,
            equipmentName: equipment.name,
            sku: equipment.sku,
            quantity: line.quantity,
            from: input.from,
            to: input.to,
            status: 'Held',
            holdExpiresAt: new Date(Date.now() + 72 * 3_600_000).toISOString(),
            confirmedAt: null,
            confirmedBy: null,
            cost: {
              amount: money(amount),
              currency: CURRENCY,
              dailyRate: equipment.dailyRate,
              days: 1,
              quantity: line.quantity,
            },
            createdAt: new Date().toISOString(),
            updatedAt: new Date().toISOString(),
          }
        })
        o.allocations.push(...created)
        const total = created.reduce((sum, a) => sum + Number(a.cost.amount), 0)
        return reply.json(201, { allocations: created, totalCost: money(total), currency: CURRENCY })
      }
      case 'GET budget': {
        const budget = budgetBody(o)
        return budget ? reply.json(200, budget) : reply.problem(404, 'The event has no budget.', 'not-found')
      }
      case 'POST budget': {
        const input = request.postDataJSON() as { totalLimit: string }
        const now = new Date().toISOString()
        o.budget = {
          id: nextId('b'),
          eventId: e.id,
          currency: CURRENCY,
          totalLimit: money(Number(input.totalLimit)),
          status: 'Draft',
          lockedAt: null,
          lockedBy: null,
          planned: '0.00',
          actual: '0.00',
          variance: '0.00',
          remaining: money(Number(input.totalLimit)),
          unassignedActual: '0.00',
          items: [],
          categories: [],
          expenseCount: 0,
          recentExpenses: [],
          evaluation: {
            total: '0.00',
            limit: '0.00',
            currency: CURRENCY,
            hasBlockingFailures: false,
            warningCount: 0,
            results: [],
            evaluatedAt: now,
          },
          createdAt: now,
          updatedAt: now,
          version: String(++version),
        }
        return reply.json(201, budgetBody(o))
      }
      case 'POST budget/items': {
        if (!o.budget) return reply.problem(404, 'The event has no budget.', 'not-found')
        const input = request.postDataJSON() as Schemas['BudgetItemInput']
        const now = new Date().toISOString()
        const item: BudgetItem = {
          id: nextId('bi'),
          category: input.category,
          description: input.description,
          quantity: input.quantity,
          unitCost: money(Number(input.unitCost)),
          amount: money(Number(input.unitCost) * input.quantity),
          source: 'Manual',
          sourceRef: null,
          createdAt: now,
          updatedAt: now,
          version: String(++version),
        }
        o.budget.items.push(item)
        o.budget.version = String(++version)
        return reply.json(201, item)
      }
      case 'GET budget/suggestions':
        return reply.json(200, { currency: CURRENCY, items: [] })
      case 'GET approvals':
        return reply.json(200, o.approvals)
      case 'POST submit-for-approval': {
        const pending = readiness(o).actions.find((a) => a.action === 'submit')
        if (!pending?.allowed)
          return reply.problem(409, 'The event is not ready for approval.', 'not-ready-for-approval')
        setStatus(o, 'UnderReview')
        const request: Schemas['ApprovalSummary'] = {
          id: nextId('ar'),
          eventId: e.id,
          eventTitle: e.title,
          eventStatus: 'UnderReview',
          organizerId,
          organizerName: 'EventOrganizer Tester',
          eventStartsAt: e.startsAt ?? null,
          eventEndsAt: e.endsAt ?? null,
          status: 'Pending',
          policyId: 'p1',
          policyName: 'Standard events',
          requiredRoleId: 'r-approver',
          requiredRole: 'EventApprover',
          minApprovals: 1,
          approvals: 0,
          requestedBy: organizerId,
          requestedAt: new Date().toISOString(),
          closedAt: null,
          budgetPlanned: budgetBody(o)?.planned ?? null,
          currency: CURRENCY,
        }
        o.approvals.unshift({ request, decisions: [] })
        return reply.json(200, { request, warnings: [], holdsExtended: [] })
      }
      case 'POST schedule': {
        const pending = readiness(o).actions.find((a) => a.action === 'schedule')
        if (!pending?.allowed) return reply.problem(409, 'The event is not ready to schedule.', 'not-ready-to-schedule')
        setStatus(o, 'Scheduled')
        if (o.budget) o.budget.status = 'Locked'
        return reply.json(200, {
          eventId: e.id,
          status: 'Scheduled',
          budgetId: o.budget?.id ?? '',
          budgetStatus: 'Locked',
          lockedAt: new Date().toISOString(),
          reservationId: activeReservation(o)?.id ?? '',
          allocationIds: o.allocations.map((a) => a.id),
        })
      }
      case 'POST transitions': {
        if (!(await ifMatches(request, o)))
          return reply.problem(412, 'The event has changed since you read it.', 'precondition-failed')
        const input = request.postDataJSON() as { to: EventStatus; reason: string | null }
        if (input.to === 'Published') {
          if (e.status !== 'Scheduled' || o.ticketTypes.length === 0)
            return reply.problem(409, 'The event cannot be published.', 'invalid-transition')
          setStatus(o, 'Published')
          e.publishedAt = new Date().toISOString()
          publish(o)
        } else if (input.to === 'Cancelled') {
          setStatus(o, 'Cancelled', input.reason)
          e.cancelledAt = new Date().toISOString()
        } else {
          setStatus(o, input.to)
        }
        return reply.json(200, e)
      }
      case 'GET attendees':
        return reply.json(200, { items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 1 })
      case 'GET attendees/export':
        return reply.csv(
          '﻿Name,Ticket type,Status,Registered at (UTC),Checked in at (UTC)\r\n',
          `attendees-${e.slug}.csv`,
        )
      case 'GET venue-shortlist':
      case 'GET venue-shortlist/': {
        // The rule-based list: the one demo venue, if it is free; the AI part is never available in this mock.
        const taken = o.reservations.some((r) => r.status === 'Held' || r.status === 'Confirmed')
        const from = e.startsAt ?? new Date().toISOString()
        const to = e.endsAt ?? from
        const price = money(hours(from, to) * Number(VENUE.hourlyRate))
        return reply.json(200, {
          eventId: e.id,
          provenance: 'rule_based',
          window: { from, to },
          currency: CURRENCY,
          attendees: e.expectedAttendance,
          budgetCeiling: null,
          entries: taken
            ? []
            : [
                {
                  venueId: VENUE.id,
                  rank: 1,
                  name: VENUE.name,
                  city: VENUE.city,
                  capacity: VENUE.capacity,
                  featureCodes: [],
                  price: { amount: price, currency: CURRENCY, hours: hours(from, to), days: 0, basis: 'Hourly' },
                  fit: { capacity: 36, price: 30, features: 30, total: 96 },
                  matchedFeatures: [],
                  missingFeatures: [],
                  score: 96,
                  caveats: [],
                  availability: 'available',
                },
              ],
          exclusions: {
            considered: 1,
            booked: taken ? 1 : 0,
            otherCurrency: 0,
            tooSmall: 0,
            tooLarge: 0,
            overBudget: 0,
          },
          ai: { state: 'not_enabled' },
          filters: { setupMinutes: 0, teardownMinutes: 0 },
          stale: false,
          computedAt: new Date().toISOString(),
        })
      }
      case 'POST venue-shortlist/runs':
        return reply.problem(501, 'AI is not enabled.', 'ai-not-enabled')
      case 'GET resource-proposal':
      case 'GET resource-proposal/': {
        // The rule-based list: one demo need (chairs for the crowd); the AI part is never available in this mock.
        const from = e.startsAt ?? new Date().toISOString()
        const to = e.endsAt ?? from
        const held = o.resourceHolds.has('chair')
        const quantity = Math.max(1, e.expectedAttendance)
        return reply.json(200, {
          eventId: e.id,
          provenance: 'rule_based',
          window: { from, to },
          currency: CURRENCY,
          attendees: e.expectedAttendance,
          lines: [
            {
              needKey: 'chair',
              label: 'Chairs',
              source: 'organizer',
              baselineQuantity: quantity,
              band: { min: Math.max(1, Math.floor(quantity * 0.75)), max: Math.ceil(quantity * 1.25) },
              items: [
                {
                  equipmentId: 'q-chair',
                  rank: 1,
                  name: 'Banquet chair',
                  sku: 'DEMO-CHAIR',
                  category: 'Furniture',
                  isSerialized: false,
                  quantity,
                  capacity: 600,
                  peakDemand: held ? quantity : 0,
                  available: held ? 600 - quantity : 600,
                  shortage: 0,
                  dailyRate: '150.00',
                  days: 1,
                  lineCost: money(150 * quantity),
                  currency: CURRENCY,
                  heldByEvent: held ? quantity : 0,
                  reason: 'Best match for “Chairs”: plenty free at the busiest moment.',
                  caveats: [],
                  availability: 'available',
                },
              ],
              alternatives: [],
              shortage: 0,
              lineTotal: money(150 * quantity),
              status: 'ok',
            },
          ],
          grandTotal: money(150 * quantity),
          totalShortage: 0,
          exclusions: { considered: 1, inactive: 0, otherCurrency: 0, noMatch: 0 },
          ai: { state: 'not_enabled' },
          filters: { setupMinutes: 0, teardownMinutes: 0 },
          stale: false,
          computedAt: new Date().toISOString(),
        })
      }
      case 'POST resource-proposal/runs':
        return reply.problem(501, 'AI is not enabled.', 'ai-not-enabled')
      case 'POST resource-proposal/allocations': {
        const input = request.postDataJSON() as {
          lines: { needKey: string; items: { equipmentId: string; quantity: number }[] }[]
        }
        o.resourceHolds.add('chair')
        return reply.json(200, {
          eventId: e.id,
          held: input.lines.length,
          notHeld: 0,
          lines: input.lines.map((l) => ({
            needKey: l.needKey,
            outcome: 'held',
            holds: l.items.map((i) => ({
              allocationId: nextId('al'),
              equipmentId: i.equipmentId,
              equipmentName: 'Banquet chair',
              quantity: i.quantity,
              holdExpiresAt: new Date(Date.now() + 72 * 3_600_000).toISOString(),
              cost: money(150 * i.quantity),
            })),
            total: money(150 * input.lines.reduce((n, x) => n + x.items.reduce((m, i) => m + i.quantity, 0), 0)),
          })),
        })
      }
      case 'GET budget-check/': {
        const budget = budgetBody(o)
        if (!budget) return reply.problem(409, 'The event has no budget.', 'invalid-state')
        return reply.json(200, budgetCheckBody(e.id, budget))
      }
      case 'POST budget-check/runs':
        return reply.problem(501, 'AI is not enabled.', 'ai-not-enabled')
      case 'POST budget-check/fixes': {
        const input = request.postDataJSON() as { fixId: string }
        const item = o.budget?.items.at(0)
        if (!o.budget || !item || input.fixId !== `reduce_quantity:${item.id}`)
          return reply.problem(409, 'The budget changed, so this fix no longer applies as shown.', 'stale-fix')
        const quantity = Math.max(1, Math.ceil(item.quantity * 0.75))
        item.quantity = quantity
        item.amount = money(quantity * Number(item.unitCost))
        touch(o)
        const check = budgetCheckBody(e.id, budgetBody(o) as Budget)
        return reply.json(200, {
          eventId: e.id,
          fixId: input.fixId,
          kind: 'reduce_quantity',
          itemId: item.id,
          outcome: 'applied',
          check,
        })
      }
      case 'GET ai-workflow/':
        return reply.json(200, workflowBody(e.id))
      case 'POST ai-workflow/stages': {
        const input = request.postDataJSON() as { kinds: string[] }
        return reply.json(200, {
          outcomes: input.kinds.map((kind) => ({
            kind,
            started: false,
            runId: null,
            problemType: 'ai-not-enabled',
            message: 'The AI service is not configured.',
          })),
          workflow: workflowBody(e.id),
        })
      }
      case 'POST ai-workflow/cancel':
        return reply.json(200, { cancelled: 0, runIds: [], workflow: workflowBody(e.id) })
      case 'GET planning-requests':
        return reply.json(200, o.requests)
      case 'POST planning-requests': {
        if (!PLANNING.includes(e.status))
          return reply.problem(409, 'Planning requests are closed for this event.', 'invalid-state')
        const input = request.postDataJSON() as Schemas['PlanningRequestInput']
        const r = input.requirements
        const saved: EventRequest = {
          id: nextId('rq'),
          eventId: e.id,
          version: o.requests.length + 1,
          objectives: input.objectives,
          requirements: {
            expectedAttendance: r.expectedAttendance,
            ...(r.preferredWindow ? { preferredWindow: r.preferredWindow } : {}),
            durationHours: r.durationHours ?? null,
            format: r.format,
            requiredVenueFeatures: r.requiredVenueFeatures ?? [],
            equipmentWishes: r.equipmentWishes ?? [],
            budgetLimit: r.budgetLimit ?? null,
            currency: r.budgetLimit ? CURRENCY : null,
            notes: r.notes ?? null,
          },
          submittedBy: organizerId,
          submittedAt: new Date().toISOString(),
        }
        o.requests.unshift(saved)
        return reply.json(201, { eventRequest: saved, aiStatus: 'not-enabled', workflowId: null })
      }
      default:
        return undefined
    }
  }

  /** Another session approves the request and confirms the venue and equipment holds. */
  function approve(eventId?: string) {
    const o = eventId ? store.get(eventId) : [...store.values()].at(-1)
    if (!o) throw new Error('No event to approve.')
    const now = new Date().toISOString()
    for (const r of o.reservations)
      if (r.status === 'Held') Object.assign(r, { status: 'Confirmed', confirmedAt: now, holdExpiresAt: null })
    for (const a of o.allocations)
      if (a.status === 'Held') Object.assign(a, { status: 'Confirmed', confirmedAt: now, holdExpiresAt: null })
    const approval = o.approvals.at(0)
    if (approval) {
      approval.request.status = 'Approved'
      approval.request.approvals = 1
      approval.request.closedAt = now
      approval.decisions.push({
        id: nextId('d'),
        approverId: 'approver',
        approverName: 'EventApprover Tester',
        roleId: 'r-approver',
        roleName: 'EventApprover',
        decision: 'Approve',
        comment: 'Looks good.',
        isOverride: false,
        decidedAt: now,
      })
    }
    setStatus(o, 'Approved')
    return o.event
  }

  return { handle, approve, events: () => [...store.values()].map((o) => o.event) }
}
