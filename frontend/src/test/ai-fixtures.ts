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
    tokensUsed: 0,
    isSample: false,
    durationMs: 4250,
    kind: 'planning',
    ...overrides,
  }
  const proposal: Schemas['ProposalV1'] = {
    id: 'p1',
    eventId,
    workflowId: run.id,
    version: 1,
    schemaVersion: '1.0',
    status: 'Validated',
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
    plan: {
      agenda: [
        { title: 'Doors and welcome', startOffsetMinutes: 0, durationMinutes: 30, description: null },
        { title: 'Main performance', startOffsetMinutes: 30, durationMinutes: 150, description: 'Two sets.' },
      ],
      tasks: [{ title: 'Confirm the venue', dueDaysBeforeEvent: 30, priority: 'High' }],
      venueCriteria: { minCapacity: 250, requiredFeatures: ['projector'], preferredFeatures: [], notes: null },
      equipmentNeeds: [{ category: 'Microphones', quantity: 4, notes: null }],
      budgetOutline: {
        lines: [
          { category: 'Venue', description: 'Venue hire', amount: '60000.00' },
          { category: 'Catering', description: 'Refreshments', amount: '20000.00' },
        ],
        total: '80000.00',
        currency: 'LKR',
      },
      assumptions: ['Demo numbers.'],
    },
    validation: [
      { ruleCode: 'AGENDA_WITHIN_EVENT', severity: 'Blocking', passed: true, message: 'The agenda fits.' },
      { ruleCode: 'BUDGET_SUM', severity: 'Blocking', passed: true, message: 'The lines add up.' },
    ],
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

/** A shortlist as GET /events/{id}/venue-shortlist answers it. */
export function venueShortlistFixture(overrides: Partial<Schemas['VenueShortlistResponse']> = {}) {
  const entry = (rank: number, name: string, extra: Partial<Schemas['VenueShortlistEntry']> = {}) => {
    const entryValue: Schemas['VenueShortlistEntry'] = {
      venueId: `v${String(rank)}`,
      rank,
      name,
      city: 'Colombo',
      capacity: 200,
      featureCodes: ['stage', 'wifi'],
      price: { amount: '40000.00', currency: 'LKR', hours: 4, days: 0, basis: 'Hourly' },
      fit: { capacity: 36, price: 20, features: 30, total: 86 },
      matchedFeatures: ['stage'],
      missingFeatures: [],
      score: 86,
      caveats: [],
      availability: 'available',
      ...extra,
    }
    return entryValue
  }
  const value: Schemas['VenueShortlistResponse'] = {
    eventId: 'e1',
    provenance: 'rule_based',
    window: { from: '2027-03-01T13:30:00Z', to: '2027-03-01T17:30:00Z' },
    currency: 'LKR',
    attendees: 150,
    budgetCeiling: '100000.00',
    entries: [entry(1, 'Lotus Hall'), entry(2, 'Palm Court', { missingFeatures: ['wifi'], score: 70 })],
    exclusions: { considered: 9, booked: 3, otherCurrency: 0, tooSmall: 2, tooLarge: 0, overBudget: 2 },
    ai: { state: 'none' },
    filters: { setupMinutes: 0, teardownMinutes: 0 },
    stale: false,
    computedAt: '2026-12-14T08:00:00Z',
    ...overrides,
  }
  return value
}
