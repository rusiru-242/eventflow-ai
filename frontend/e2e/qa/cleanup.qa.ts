import { expect, test } from '@playwright/test'
import { call, rows } from './qa-api.ts'
import { loadCredentials, writesAllowed } from './qa-config.ts'

/**
 * Removes what the flows created, as the QA administrator, and reports what remains: events (Draft: deleted; others: cancelled), the QA venue and equipment
 * (deactivated), the QA approval policy (deactivated). Audit rows and cancelled events are kept by design. Run it before `qa-users disable`.
 */
test.skip(!writesAllowed(), 'QA_ALLOW_WRITES=1 is required: cleanup deletes and cancels.')

interface EventRow {
  id: string
  title: string
  status: string
  version?: string
}
interface Named {
  id: string
  name: string
  isActive?: boolean
}
interface Policy {
  id: string
  name: string
  isActive: boolean
  appliesTo: string
  condition: unknown
  requiredRole: string
  minApprovals: number
  sortOrder: number
}

test('cleanup: QA events, venue, equipment and policy', async () => {
  const { runId } = loadCredentials()
  const tag = `QA ${runId}`
  const summary: string[] = []

  // The organizer owns the events (an administrator does not see other people's drafts), so they are cleaned up as the organizer.
  // An event waiting for approval is first rejected by a QA approver; then it can be cancelled.
  const events = await call('GET', '/api/v1/events/mine?pageSize=100', { slot: 'organizer' })
  expect(events.status).toBe(200)
  for (const ev of rows<EventRow>(events.body).filter((e) => e.title.startsWith(tag))) {
    let status = ev.status
    if (status === 'Draft') {
      const r = await call('DELETE', `/api/v1/events/${ev.id}`, { slot: 'organizer' })
      summary.push(`event ${ev.title}: delete -> ${String(r.status)}`)
      continue
    }
    if (status === 'UnderReview') {
      const inbox = await call('GET', '/api/v1/approvals?status=Pending&pageSize=100', { slot: 'approver1' })
      const pending = rows<{ id: string; eventId?: string }>(inbox.body).find((x) => x.eventId === ev.id)
      if (pending) {
        const r = await call('POST', `/api/v1/approvals/${pending.id}/decisions`, {
          slot: 'approver1',
          body: { decision: 'Reject', comment: 'QA cleanup' },
        })
        summary.push(`event ${ev.title}: reject pending request -> ${String(r.status)}`)
        status = ((await call('GET', `/api/v1/events/${ev.id}`, { slot: 'organizer' })).body as EventRow).status
      }
    }
    if (status !== 'Cancelled' && status !== 'Rejected') {
      const r = await call('POST', `/api/v1/events/${ev.id}/transitions`, {
        slot: 'organizer',
        body: { to: 'Cancelled', reason: 'QA cleanup' },
      })
      summary.push(`event ${ev.title}: cancel (${status}) -> ${String(r.status)}`)
    }
  }

  const venues = await call('GET', '/api/v1/venues?pageSize=100', { slot: 'admin' })
  for (const v of rows<Named>(venues.body).filter((x) => x.name.startsWith(tag))) {
    const r = await call('DELETE', `/api/v1/venues/${v.id}`, { slot: 'admin' })
    summary.push(`venue ${v.name}: delete -> ${String(r.status)}`)
  }
  const equipment = await call('GET', '/api/v1/equipment?pageSize=100', { slot: 'admin' })
  for (const e of rows<Named>(equipment.body).filter((x) => x.name.startsWith(tag))) {
    const r = await call('DELETE', `/api/v1/equipment/${e.id}`, { slot: 'admin' })
    summary.push(`equipment ${e.name}: delete -> ${String(r.status)}`)
  }
  const policies = await call('GET', '/api/v1/approval-policies?pageSize=100', { slot: 'admin' })
  for (const p of rows<Policy>(policies.body).filter((x) => x.name.startsWith(tag) && x.isActive)) {
    const r = await call('PUT', `/api/v1/approval-policies/${p.id}`, {
      slot: 'admin',
      body: {
        name: p.name,
        appliesTo: p.appliesTo,
        condition: p.condition,
        requiredRole: p.requiredRole,
        minApprovals: p.minApprovals,
        sortOrder: p.sortOrder,
        isActive: false,
      },
    })
    summary.push(`policy ${p.name}: deactivate -> ${String(r.status)}`)
  }

  test.info().annotations.push({ type: 'cleanup', description: summary.join('; ') || 'nothing to clean' })
  console.log(summary.join('\n') || 'nothing to clean')
  expect(events.status).toBe(200)
})
