import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { StatusBadge } from '@/components/status-badge'
import { STATUS_TONES, statusLabel, type StatusDomain } from '@/lib/statuses'

/** The backend status enums, read from source so a new enum value without a tone fails this test. */
const enumSources = import.meta.glob<string>('../../../backend/src/EventFlow.Domain/**/*Status.cs', {
  query: '?raw',
  import: 'default',
  eager: true,
})

const DOMAIN_FOR_ENUM: Record<string, StatusDomain> = {
  EventStatus: 'event',
  ApprovalRequestStatus: 'approval',
  BookingStatus: 'booking',
  AiWorkflowStatus: 'aiWorkflow',
  AiStepStatus: 'aiStep',
  AiProposalStatus: 'aiProposal',
  RegistrationStatus: 'registration',
  TicketStatus: 'ticket',
  BudgetStatus: 'budget',
  EquipmentUnitStatus: 'equipmentUnit',
}

function enumValues(source: string): string[] {
  const body = /enum\s+\w+\s*\{([^}]*)\}/.exec(source)?.[1] ?? ''
  return body
    .split(',')
    .map((member) => member.replace(/\/\/.*$/gm, '').trim())
    .filter(Boolean)
    .map((member) => member.split('=')[0]?.trim() ?? '')
}

describe('StatusBadge', () => {
  it('has a tone for every value of every backend status enum, and nothing more', () => {
    const files = Object.entries(enumSources)
    expect(files.length).toBe(Object.keys(DOMAIN_FOR_ENUM).length)
    for (const [path, source] of files) {
      const enumName = /(\w+)\.cs$/.exec(path)?.[1] ?? ''
      const domain = DOMAIN_FOR_ENUM[enumName]
      expect(domain, `No StatusBadge domain for ${enumName}`).toBeDefined()
      if (!domain) continue
      expect(Object.keys(STATUS_TONES[domain]).sort(), enumName).toEqual(enumValues(source).sort())
    }
  })

  it('shows text and an icon for every status, never colour alone', () => {
    for (const [domain, tones] of Object.entries(STATUS_TONES)) {
      for (const [status, tone] of Object.entries(tones)) {
        const { container, unmount } = render(<StatusBadge domain={domain as StatusDomain} status={status as never} />)
        const badge = container.firstElementChild
        expect(badge).toHaveAttribute('data-tone', tone)
        expect(badge).toHaveTextContent(statusLabel(status))
        expect(badge?.querySelector('svg[aria-hidden="true"]')).not.toBeNull()
        unmount()
      }
    }
  })

  it('turns enum names into readable labels', () => {
    render(<StatusBadge domain="event" status="ChangesRequested" />)
    expect(screen.getByText('Changes requested')).toBeInTheDocument()
    expect(statusLabel('PlanningFailed')).toBe('Planning failed')
    expect(statusLabel('InUse')).toBe('In use')
  })
})
