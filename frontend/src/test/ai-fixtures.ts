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

export function resourceProposalFixture(overrides: Partial<Schemas['ResourceProposalResponse']> = {}) {
  const item = (n: number, name: string, extra: Partial<Schemas['ResourceItem']> = {}) => {
    const value: Schemas['ResourceItem'] = {
      equipmentId: `q${String(n)}`,
      rank: 1,
      name,
      sku: `SKU-${String(n)}`,
      category: 'Furniture',
      isSerialized: false,
      quantity: 120,
      capacity: 600,
      peakDemand: 0,
      available: 600,
      shortage: 0,
      dailyRate: '150.00',
      days: 1,
      lineCost: '18000.00',
      currency: 'LKR',
      heldByEvent: 0,
      caveats: [],
      availability: 'available',
      ...extra,
    }
    return value
  }
  const chairs: Schemas['ResourceLine'] = {
    needKey: 'chair',
    label: 'Chairs',
    source: 'plan',
    baselineQuantity: 120,
    band: { min: 90, max: 150 },
    items: [item(1, 'Banquet chair', { reason: 'Best match for “Chairs”: 600 free at the busiest moment.' })],
    alternatives: [
      {
        equipmentId: 'q2',
        name: 'Folding chair',
        category: 'Furniture',
        isSerialized: false,
        available: 200,
        dailyRate: '90.00',
        currency: 'LKR',
      },
    ],
    shortage: 0,
    lineTotal: '18000.00',
    status: 'ok',
  }
  const projector: Schemas['ResourceLine'] = {
    needKey: 'projector',
    label: 'Projector',
    source: 'organizer',
    baselineQuantity: 3,
    band: { min: 2, max: 4 },
    items: [
      item(21, 'Full HD projector', {
        category: 'Video & Projection',
        isSerialized: true,
        quantity: 3,
        capacity: 5,
        peakDemand: 4,
        available: 1,
        shortage: 2,
        dailyRate: '12000.00',
        lineCost: '36000.00',
        availability: 'short',
      }),
    ],
    alternatives: [],
    shortage: 2,
    lineTotal: '36000.00',
    status: 'shortage',
  }
  const value: Schemas['ResourceProposalResponse'] = {
    eventId: 'e1',
    provenance: 'rule_based',
    window: { from: '2027-03-01T13:30:00Z', to: '2027-03-01T17:30:00Z' },
    currency: 'LKR',
    attendees: 120,
    lines: [chairs, projector],
    grandTotal: '54000.00',
    totalShortage: 2,
    exclusions: { considered: 30, inactive: 0, otherCurrency: 0, noMatch: 20 },
    ai: { state: 'none' },
    filters: { setupMinutes: 0, teardownMinutes: 0 },
    stale: false,
    computedAt: '2026-12-18T08:00:00Z',
    ...overrides,
  }
  return value
}

type BudgetCheck = Schemas['BudgetCheckResponse']

/** A budget over its limit: one blocking rule fails and one candidate fix would make it pass. */
export function budgetCheckFixture(overrides: Partial<BudgetCheck> = {}): BudgetCheck {
  return {
    eventId: 'e1',
    provenance: 'rule_based',
    currency: 'LKR',
    total: '15000.00',
    limit: '13000.00',
    hasBlockingFailures: true,
    warningCount: 0,
    rules: [
      {
        ruleCode: 'TOTAL_WITHIN_LIMIT',
        ruleName: 'Total within limit',
        ruleType: 'TotalWithinLimit',
        severity: 'Blocking',
        passed: false,
        message: 'The total is above the limit.',
        details: {},
        explanation: 'The planned total is above the limit, so this blocking rule is not met.',
        explanationSource: 'template',
      },
      {
        ruleCode: 'VENUE_SHARE_MAX',
        ruleName: 'Venue share at most 50%',
        ruleType: 'CategoryShareMax',
        severity: 'Warning',
        passed: true,
        message: 'Venue is within its share.',
        details: {},
        explanation: '',
        explanationSource: 'template',
      },
    ],
    fixes: [
      {
        fix: {
          id: 'reduce_quantity:11111111111111111111111111111111',
          kind: 'reduce_quantity',
          title: 'Reduce “Banners” from 10 to 8',
          itemId: '11111111-1111-1111-1111-111111111111',
          category: 'Marketing',
          description: 'Banners',
          newQuantity: '8',
          unitCost: '1000.00',
          newAmount: '8000.00',
          effect: {
            totalBefore: '15000.00',
            totalAfter: '13000.00',
            delta: '-2000.00',
            failingBefore: 1,
            failingAfter: 0,
            ruleChanges: [{ ruleCode: 'TOTAL_WITHIN_LIMIT', passedBefore: false, passedAfter: true }],
          },
        },
        rank: 1,
        recommended: true,
        reason: null,
        tradeOff: null,
        recommendedBy: 'rules',
      },
    ],
    risks: [],
    note: null,
    approval: {
      policyFound: true,
      policyName: 'Standard proposal',
      minApprovals: 1,
      requiredRole: 'Approver',
      note: 'One approval is needed.',
    },
    context: { planTotal: null, venueHolds: null, equipmentHolds: null, lineCount: 2 },
    ai: { state: 'none', runId: null, proposalId: null, message: null },
    stale: false,
    fingerprint: 'fp1',
    computedAt: '2027-01-01T00:00:00Z',
    authority:
      'The deterministic rule results above are the only compliance verdict. AI text explains them; it cannot change them.',
    ...overrides,
  }
}

type Workflow = Schemas['AiWorkflowView']

export function workflowFixture(overrides: Partial<Workflow> = {}): Workflow {
  const stage = (kind: string, title: string, link: string, extra: Partial<Schemas['WorkflowStage']> = {}) => ({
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
    link: `/organizer/events/e1/${link}`,
    ...extra,
  })
  return {
    eventId: 'e1',
    aiEnabled: true,
    stages: [
      stage('planning', 'Plan', 'planning'),
      stage('venue_search', 'Venue shortlist', 'find-venue'),
      stage('resource_search', 'Equipment list', 'find-equipment'),
      stage('budget_check', 'Budget check', 'budget-check'),
    ],
    checkpoints: [
      { key: 'plan_accepted', title: 'You accept a plan', done: false, detail: 'Review the AI plan yourself.' },
      { key: 'venue_held', title: 'You hold a venue', done: false, detail: 'Request the hold yourself.' },
    ],
    quota: { used: 2, cap: 12, remaining: 10, windowHours: 24 },
    nextAction: 'planning',
    hasActiveRuns: false,
    note: 'Every stage is optional.',
    ...overrides,
  }
}
