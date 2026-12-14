import type { components } from '../lib/api/schema.d.ts'

type Schemas = components['schemas']

/** A finished demo run with its proposal. Used by the unit tests and the Playwright mocks. */
export function aiRunDetailFixture(eventId = 'e1', overrides: Partial<Schemas['AiRunSummary']> = {}) {
  const run: Schemas['AiRunSummary'] = {
    id: 'run-1',
    eventId,
    eventTitle: 'Harbour Jazz Night',
    status: 'AwaitingReview',
    progressStep: 'assemble_proposal',
    progressPercent: 100,
    attemptCount: 1,
    error: null,
    model: 'fake',
    correlationId: null,
    createdAt: '2026-12-14T08:00:00Z',
    startedAt: '2026-12-14T08:00:01Z',
    finishedAt: '2026-12-14T08:00:05Z',
    proposalId: 'p1',
    ...overrides,
  }
  const proposal: Schemas['ProposalV1'] = {
    id: 'p1',
    eventId,
    workflowId: run.id,
    version: 1,
    schemaVersion: '1.0',
    status: 'Draft',
    requirements: {
      expectedAttendance: 200,
      format: 'InPerson',
      requiredVenueFeatures: ['projector'],
      summary: 'Demo summary for 200 guests.',
    },
    venueOptions: [
      {
        venueId: 'v1',
        rank: 1,
        window: { from: '2027-03-01T13:30:00Z', to: '2027-03-01T17:30:00Z' },
        fitReasons: ['Harbour Hall holds 400'],
        conflicts: [],
        priceEstimate: '60000.00',
        currency: 'LKR',
      },
    ],
    resourcePlan: [],
    costEstimate: {
      lines: [{ category: 'Venue', description: 'Venue hire', amount: '60000.00' }],
      total: '60000.00',
      currency: 'LKR',
    },
    risks: [{ code: 'demo', severity: 'Warning', message: 'This is demo output.' }],
    requiredApprovals: [],
    complianceFlags: [],
    createdAt: '2026-12-14T08:00:05Z',
  }
  const detail: Schemas['AiRunDetail'] = {
    run,
    steps: [
      {
        id: 's1',
        workflowId: run.id,
        stepKey: 'collect_context',
        agent: 'planning',
        status: 'Succeeded',
        summary: null,
      },
    ],
    proposals: run.proposalId ? [proposal] : [],
    canCancel: run.status === 'Queued' || run.status === 'Running',
    canRetry: run.status === 'Failed',
  }
  return detail
}
