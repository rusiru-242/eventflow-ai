/** Project phases that build the pages which are still placeholders (docs/PROJECT_PROGRESS.md). */
export const PHASES = {
  5: 'Event & Registration Management',
  6: 'Venue & Scheduling Management',
  7: 'Equipment & Resource Management',
  8: 'Budget & Approval Management',
  9: 'Public Website & Attendee Portal',
  10: 'Organizer Portal',
  11: 'Admin Dashboard',
  13: 'AI Planning & Coordination Agent',
  14: 'AI Venue Scheduling Agent',
  15: 'AI Resource Allocation Agent',
  16: 'AI Budget & Compliance Agent',
  17: 'Complete Multi-Agent Workflow Integration',
} as const

export type PhaseNumber = keyof typeof PHASES

export function phaseLabel(phase: PhaseNumber): string {
  return `Phase ${String(phase).padStart(2, '0')} — ${PHASES[phase]}`
}
