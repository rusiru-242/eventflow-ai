/**
 * The single mapping from domain status values to badge tones. The values mirror the backend enums in
 * backend/src/EventFlow.Domain (a unit test compares them), so every status the API can return has a tone.
 * Tones are colour AND icon; the badge always shows the text, so meaning never depends on colour alone.
 */
export type StatusTone = 'neutral' | 'info' | 'progress' | 'ai' | 'success' | 'warning' | 'danger'

export const STATUS_TONES = {
  /** events.status (DATABASE_DESIGN §7.2 lifecycle). */
  event: {
    Draft: 'neutral',
    Submitted: 'info',
    Planning: 'ai',
    PlanningFailed: 'danger',
    ProposalReady: 'ai',
    UnderReview: 'warning',
    ChangesRequested: 'warning',
    Approved: 'success',
    Scheduled: 'progress',
    Published: 'success',
    Completed: 'neutral',
    Cancelled: 'neutral',
    Rejected: 'danger',
  },
  /** approval_requests.status */
  approval: {
    Pending: 'warning',
    Approved: 'success',
    Rejected: 'danger',
    ChangesRequested: 'warning',
    Cancelled: 'neutral',
  },
  /** venue_reservations.status and resource_allocations.status */
  booking: {
    Held: 'warning',
    Confirmed: 'success',
    Released: 'neutral',
    Cancelled: 'neutral',
  },
  /** ai_workflows.status */
  aiWorkflow: {
    Queued: 'neutral',
    Running: 'ai',
    Succeeded: 'success',
    Failed: 'danger',
    TimedOut: 'danger',
    Cancelled: 'neutral',
    AwaitingReview: 'warning',
  },
  /** ai_workflow_steps.status */
  aiStep: {
    Pending: 'neutral',
    Running: 'ai',
    Succeeded: 'success',
    Failed: 'danger',
    Skipped: 'neutral',
  },
  /** ai_proposals.status */
  aiProposal: {
    Draft: 'neutral',
    Validated: 'info',
    Invalid: 'danger',
    UnderReview: 'warning',
    Approved: 'success',
    Rejected: 'danger',
    Superseded: 'neutral',
    Executed: 'progress',
  },
  /** event_registrations.status */
  registration: { Registered: 'success', Cancelled: 'neutral' },
  /** tickets.status */
  ticket: { Valid: 'success', Used: 'neutral', Cancelled: 'neutral' },
  /** event_budgets.status */
  budget: { Draft: 'neutral', Locked: 'progress' },
  /** equipment_units.status */
  equipmentUnit: { Available: 'success', InUse: 'progress', Maintenance: 'warning', Retired: 'neutral' },
} as const satisfies Record<string, Record<string, StatusTone>>

export type StatusDomain = keyof typeof STATUS_TONES
export type StatusValue<D extends StatusDomain> = keyof (typeof STATUS_TONES)[D] & string

/** "ChangesRequested" → "Changes requested", "TimedOut" → "Timed out". */
export function statusLabel(value: string): string {
  const words = value.replace(/([a-z])([A-Z])/g, '$1 $2').split(' ')
  return words.map((word, index) => (index === 0 ? word : word.toLowerCase())).join(' ')
}

export function statusTone(domain: StatusDomain, value: string): StatusTone {
  const tones: Record<string, StatusTone> = STATUS_TONES[domain]
  return tones[value] ?? 'neutral'
}
