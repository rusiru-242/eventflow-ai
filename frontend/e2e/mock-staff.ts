import type { Request } from '@playwright/test'
import type { components } from '../src/lib/api/schema.d.ts'
import { meFor, ROLE_NAMES, ROLE_PERMISSIONS, type RoleName } from '../src/test/role-permissions.ts'
import type { Reply } from './mock-organizer.ts'

type Schemas = components['schemas']

const HOUR = 3_600_000
/** Noon today in Asia/Colombo, plus `hours`: calendar entries never cross midnight. */
function at(hours: number): string {
  const day = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Colombo' }).format(new Date())
  return new Date(Date.parse(`${day}T12:00:00+05:30`) + hours * HOUR).toISOString()
}

const VENUE: Schemas['VenueResponse'] = {
  id: 'v-staff',
  name: 'Harbour Hall',
  slug: 'harbour-hall',
  description: null,
  addressLine1: '1 Marine Drive',
  addressLine2: null,
  city: 'Colombo',
  region: null,
  postalCode: null,
  country: 'Sri Lanka',
  capacity: 400,
  hourlyRate: '15000.00',
  dailyRate: null,
  currency: 'LKR',
  timeZone: 'Asia/Colombo',
  isActive: true,
  managerId: 'm1',
  canManage: true,
  features: [],
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  version: '1',
}

/**
 * Test data for the staff screens (never shipped): one held reservation, one held allocation, one approval request
 * needing two approvals. Endpoints not listed fall through to the other mocks.
 */
export function createStaffMock(role: RoleName) {
  const permissions = new Set<string>(ROLE_PERMISSIONS[role])
  const staff = !['Attendee', 'EventOrganizer'].includes(role)
  const me = meFor(role)

  const reservation: Schemas['ReservationCalendarItem'] = {
    id: 'res-held',
    venueId: VENUE.id,
    venueName: VENUE.name,
    eventId: 'ev-1',
    eventTitle: 'Harbour Product Launch',
    organizerId: 'org-1',
    organizerName: 'Nimal Perera',
    from: at(1),
    to: at(3),
    status: 'Held',
    holdExpiresAt: new Date(Date.now() + 30 * HOUR).toISOString(),
    price: '30000.00',
    currency: 'LKR',
    confirmedAt: null,
  }
  const allocation: Schemas['AllocationCalendarItem'] = {
    id: 'al-held',
    equipmentId: 'q-mic',
    equipmentName: 'Wireless microphone',
    eventId: 'ev-1',
    eventTitle: 'Harbour Product Launch',
    organizerId: 'org-1',
    organizerName: 'Nimal Perera',
    quantity: 4,
    from: at(1),
    to: at(3),
    status: 'Held',
    holdExpiresAt: new Date(Date.now() + 30 * HOUR).toISOString(),
    confirmedAt: null,
  }
  const blocks: Schemas['VenueBlockResponse'][] = []
  const movements: Schemas['MovementResponse'][] = []
  const users: Schemas['UserSummary'][] = ROLE_NAMES.map((name, i) => ({
    id: `user-${String(i)}`,
    email: `${name.toLowerCase()}@example.test`,
    firstName: name,
    lastName: 'Tester',
    emailConfirmed: true,
    isLockedOut: false,
    lockoutEnd: null,
    roles: [name],
  }))
  const roles = ROLE_NAMES.map((name, i) => ({
    id: `role-${String(i)}`,
    name,
    permissions: [...ROLE_PERMISSIONS[name]] as string[],
  }))
  const allCodes = [...new Set(roles.flatMap((r) => r.permissions))].sort()

  const request: Schemas['ApprovalSummary'] = {
    id: 'apr-1',
    eventId: 'ev-1',
    eventTitle: 'Harbour Product Launch',
    eventStatus: 'UnderReview',
    organizerId: 'org-1',
    organizerName: 'Nimal Perera',
    eventStartsAt: at(24 * 30),
    eventEndsAt: at(24 * 30 + 3),
    status: 'Pending',
    policyId: 'pol-1',
    policyName: 'High value events',
    requiredRoleId: 'role-4',
    requiredRole: 'EventApprover',
    minApprovals: 2,
    approvals: 0,
    requestedBy: 'org-1',
    requestedAt: new Date(Date.now() - HOUR).toISOString(),
    closedAt: null,
    budgetPlanned: '750000.00',
    currency: 'LKR',
  }
  const decisions: Schemas['ApprovalDecisionResponse'][] = []

  const paged = <T>(items: T[]) => ({ items, page: 1, pageSize: 20, totalCount: items.length, totalPages: 1 })
  const summary = () => {
    const out = movements.reduce((n, m) => n + (m.type === 'CheckOut' ? m.quantity : 0), 0)
    const back = movements.reduce((n, m) => n + (m.type === 'Return' ? m.quantity : 0), 0)
    return { allocated: 4, checkedOut: out, returned: back, damaged: 0, lost: 0, outstanding: out - back }
  }

  async function handle(method: string, path: string, url: URL, req: Request, reply: Reply): Promise<boolean> {
    if (!staff || !path.startsWith('/api/v1/')) return false
    const p = path.slice('/api/v1'.length)
    const body = (): unknown => req.postDataJSON()
    const key = `${method} ${p}`
    const has = (...codes: string[]) => codes.some((c) => permissions.has(c))

    switch (key) {
      case 'GET /admin/overview':
        return reply.json(200, {
          usersByRole: has('users.manage') ? roles.map((r) => ({ role: r.name, count: 1 })) : null,
          eventsByStatus: has('events.read_any') ? [{ status: 'UnderReview', count: 1 }] : null,
          pendingApprovals: has('approvals.decide_assigned', 'approvals.override') ? 1 : null,
          holdsExpiring: {
            venue: has('reservations.read_any') ? 1 : null,
            equipment: has('allocations.read_any') ? 1 : null,
          },
          activeShortages: has('allocations.read_any') ? 0 : null,
          outbox: has('settings.manage', 'ai.monitor') ? { pending: 0, deadLetter: 0 } : null,
          recentActivity: has('audit.read') ? [] : null,
          generatedAt: new Date().toISOString(),
        })
      case 'GET /admin/system-health':
        return reply.json(200, {
          version: 'e2e',
          databaseHealthy: true,
          outbox: { pending: 0, deadLetter: 0 },
          email: { status: 'Configured', sent: 0, failed: 0, dropped: 0 },
          jobs: [],
          note: 'Job status is kept per API instance.',
          checkedAt: new Date().toISOString(),
        })
      case 'GET /users': {
        const wanted = url.searchParams.get('role')
        return reply.json(200, paged(users.filter((u) => !wanted || u.roles.includes(wanted))))
      }
      case 'POST /users': {
        const input = body() as Schemas['CreateUserRequest']
        const created = {
          id: `user-${String(users.length)}`,
          email: input.email,
          firstName: input.firstName,
          lastName: input.lastName,
          emailConfirmed: false,
          isLockedOut: false,
          lockoutEnd: null,
          roles: input.roles,
        }
        users.unshift(created)
        return reply.json(201, created)
      }
      case 'GET /roles':
        return reply.json(
          200,
          roles.map((r) => ({
            id: r.id,
            name: r.name,
            description: r.name,
            isSystem: true,
            permissionCount: r.permissions.length,
            userCount: 1,
          })),
        )
      case 'GET /permissions':
        return reply.json(
          200,
          allCodes.map((code) => ({ code, module: code.split('.')[0], description: code })),
        )
      case 'GET /events':
        return reply.json(200, paged([]))
      case 'GET /venues':
        return reply.json(200, paged([{ ...VENUE, featureCodes: [] }]))
      case `GET /venues/${VENUE.id}`:
        return reply.json(200, VENUE)
      case 'GET /venue-features':
        return reply.json(200, [])
      case `GET /venues/${VENUE.id}/blocks`:
        return reply.json(200, blocks)
      case `POST /venues/${VENUE.id}/blocks`: {
        const input = body() as Schemas['VenueBlockInput']
        const block = { id: `block-${String(blocks.length)}`, venueId: VENUE.id, createdAt: at(0), ...input }
        blocks.push(block)
        return reply.json(201, block)
      }
      case `GET /venues/${VENUE.id}/availability`:
        return reply.json(200, {
          venueId: VENUE.id,
          from: at(-240),
          to: at(240),
          detailed: true,
          busy: blocks.map((b) => ({ kind: 'Blocked', from: b.from, to: b.to, reason: b.reason })),
        })
      case 'GET /reservations':
        return reply.json(200, paged([reservation]))
      case `POST /reservations/${reservation.id}/confirm`:
        reservation.status = 'Confirmed'
        reservation.holdExpiresAt = null
        return reply.json(200, reservation)
      case 'GET /equipment-categories':
        return reply.json(200, [{ id: 'qc-audio', name: 'Audio', equipmentCount: 1 }])
      case 'GET /equipment':
        return reply.json(
          200,
          paged([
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
              currency: 'LKR',
              isSerialized: false,
              isActive: true,
            },
          ]),
        )
      case 'GET /equipment/q-mic':
        return reply.json(200, { id: 'q-mic', name: 'Wireless microphone', isSerialized: false })
      case 'GET /allocations':
        return reply.json(200, paged([allocation]))
      case `POST /allocations/${allocation.id}/confirm`:
        allocation.status = 'Confirmed'
        allocation.holdExpiresAt = null
        return reply.json(200, allocation)
      case `GET /allocations/${allocation.id}/movements`:
        return reply.json(200, { allocationId: allocation.id, summary: summary(), movements })
      case `POST /allocations/${allocation.id}/movements`: {
        const input = body() as Schemas['MovementRequest']
        movements.push({
          id: `mv-${String(movements.length)}`,
          allocationId: allocation.id,
          type: input.type,
          quantity: input.quantity,
          equipmentUnitId: null,
          serialNumber: null,
          occurredAt: new Date().toISOString(),
          performedBy: me.id,
          notes: input.notes ?? null,
        })
        return reply.json(201, { movement: movements.at(-1), summary: summary() })
      }
      case 'GET /resources/shortages':
        return reply.json(200, { from: at(0), to: at(24), items: [] })
      case 'GET /approvals':
        return reply.json(200, paged(request.status === 'Pending' ? [request] : []))
      case `GET /approvals/${request.id}/ai-assistance`:
        return reply.json(200, {
          approvalId: request.id,
          eventId: request.eventId,
          used: false,
          runs: [],
          humanActions: [],
          ruleExplanations: [],
          statement:
            'AI only proposes. The rule results are computed by the backend and are the only compliance verdict.',
        })
      case `GET /approvals/${request.id}`:
        return reply.json(200, {
          request,
          decisions,
          event: {
            id: 'ev-1',
            title: request.eventTitle,
            status: request.eventStatus,
            organizerId: 'org-1',
            organizerName: 'Nimal Perera',
            categoryName: 'Concert',
            categorySlug: 'concert',
            startsAt: request.eventStartsAt,
            endsAt: request.eventEndsAt,
            timeZone: 'Asia/Colombo',
            expectedAttendance: 300,
          },
          budget: {
            id: 'bud-1',
            currency: 'LKR',
            totalLimit: '800000.00',
            planned: '750000.00',
            status: 'Draft',
            items: [],
            evaluation: {
              total: '750000.00',
              limit: '800000.00',
              currency: 'LKR',
              hasBlockingFailures: false,
              warningCount: 0,
              results: [
                {
                  ruleCode: 'TOTAL',
                  ruleName: 'Total within limit',
                  ruleType: 'TotalWithinLimit',
                  severity: 'Blocking',
                  passed: true,
                  message: 'Within the limit.',
                  details: {},
                },
              ],
              evaluatedAt: at(0),
            },
          },
          reservation: null,
          allocations: [],
        })
      case `POST /approvals/${request.id}/decisions`: {
        const input = body() as Schemas['DecisionInput']
        decisions.push({
          id: `d-${String(decisions.length)}`,
          approverId: me.id,
          approverName: `${me.firstName} ${me.lastName}`,
          roleId: 'role-4',
          roleName: 'EventApprover',
          decision: input.decision,
          comment: input.comment ?? null,
          isOverride: input.override ?? false,
          decidedAt: new Date().toISOString(),
        })
        request.approvals = decisions.filter((d) => d.decision === 'Approve').length
        return reply.json(200, { request, decision: decisions.at(-1), eventStatus: request.eventStatus })
      }
      case 'GET /events/ev-1/readiness':
        return reply.json(200, {
          eventId: 'ev-1',
          status: 'UnderReview',
          actions: [],
          items: [{ key: 'dates', label: 'Start and end time', ok: true, detail: '', link: null, requiredFor: [] }],
          warnings: [],
          evaluatedAt: at(0),
          timeZone: 'Asia/Colombo',
          version: '1',
        })
      case 'GET /approval-policies':
      case 'GET /budget-rules':
        return reply.json(200, [])
      case 'GET /budgets':
      case 'GET /audit-logs':
      case 'GET /contact-messages':
        return reply.json(200, paged([]))
      case 'GET /settings':
        return reply.json(200, [])
    }

    const rolePermissions = /^\/roles\/([^/]+)\/permissions$/.exec(p)
    const found = roles.find((r) => r.id === rolePermissions?.[1])
    if (found && method === 'GET') {
      return reply.json(200, { roleId: found.id, roleName: found.name, permissions: found.permissions })
    }
    if (found && method === 'PUT') {
      found.permissions = (body() as Schemas['SetRolePermissionsRequest']).permissions
      return reply.noContent()
    }
    return false
  }

  return { handle, roles }
}
