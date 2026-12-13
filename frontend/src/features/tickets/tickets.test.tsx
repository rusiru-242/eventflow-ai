import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import { buildIcs, escapeIcsText, icsFileName } from '@/features/tickets/ics'
import { qrPath } from '@/features/tickets/qr'
import { useAuthStore } from '@/stores/auth-store'
import { problem } from '@/test/auth-fixtures'
import { pageOf, ticketFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

const PAYLOAD = 'v1.k1.e1.signature-abc'

function signIn() {
  useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
  server.use(meAs('Attendee'))
}

describe('QR code', () => {
  it('encodes the payload as dark modules of a square matrix', () => {
    const { size, d } = qrPath(PAYLOAD)
    expect(size).toBeGreaterThanOrEqual(21)
    expect((size - 17) % 4).toBe(0) // QR versions are 21, 25, 29, ... modules wide
    expect(d).toMatch(/^M0 0h1v1h-1z/) // the top-left finder pattern starts dark
    expect(qrPath(PAYLOAD).d).toBe(d)
    expect(qrPath(`${PAYLOAD}x`).d).not.toBe(d)
  })
})

describe('calendar file', () => {
  it('builds an RFC 5545 event in UTC with escaped text and CRLF lines', () => {
    const ics = buildIcs(
      {
        uid: 'k1',
        title: 'Jazz, Blues; and more',
        startsAt: '2027-03-01T13:30:00Z',
        endsAt: '2027-03-01T17:30:00Z',
        description: 'Line one\nLine two',
        url: 'https://app.example/events/jazz',
      },
      new Date('2026-12-13T00:00:00Z'),
    )
    expect(ics).toContain('BEGIN:VCALENDAR\r\nVERSION:2.0\r\n')
    expect(ics).toContain('UID:k1@eventflow\r\n')
    expect(ics).toContain('DTSTART:20270301T133000Z\r\n')
    expect(ics).toContain('DTEND:20270301T173000Z\r\n')
    expect(ics).toContain('DTSTAMP:20261213T000000Z\r\n')
    expect(ics).toContain('SUMMARY:Jazz\\, Blues\\; and more\r\n')
    expect(ics).toContain('DESCRIPTION:Line one\\nLine two\r\n')
    expect(ics.endsWith('END:VCALENDAR\r\n')).toBe(true)
    expect(escapeIcsText('a\\b')).toBe('a\\\\b')
    expect(icsFileName('Harbour Jazz Night!')).toBe('harbour-jazz-night.ics')
  })

  it('folds long lines at 75 octets', () => {
    const ics = buildIcs({ uid: 'k1', title: 'x'.repeat(200), startsAt: '2027-03-01T13:30:00Z' })
    for (const line of ics.split('\r\n')) expect(new TextEncoder().encode(line).length).toBeLessThanOrEqual(75)
    expect(ics).toContain('\r\n x')
  })
})

describe('tickets pages', () => {
  it('lists the tickets and opens a valid one as a QR code with a calendar download', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/me/tickets`, () =>
        HttpResponse.json(pageOf([ticketFixture(), ticketFixture({ id: 'k2', status: 'Cancelled' })])),
      ),
      http.get(`${API}/api/v1/me/tickets/k1`, () => HttpResponse.json(ticketFixture())),
      http.get(`${API}/api/v1/tickets/k1/qr`, () =>
        HttpResponse.json({ ticketId: 'k1', eventId: 'e1', status: 'Valid', payload: PAYLOAD }),
      ),
    )
    const { router } = renderApp('/app/tickets')
    const user = userEvent.setup()

    expect(await screen.findAllByRole('heading', { name: 'Harbour Jazz Night' })).toHaveLength(2)
    expect(screen.getByRole('link', { name: 'Details' })).toHaveAttribute('href', '/app/tickets/k2')
    await user.click(screen.getByRole('link', { name: 'Show QR code' }))
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/app/tickets/k1')
    })

    const qr = await screen.findByRole('img', { name: 'QR code for your General ticket to Harbour Jazz Night' })
    expect(qr.querySelector('path')?.getAttribute('d')).toBe(qrPath(PAYLOAD).d)
    expect(screen.getByText('Show this code at the entrance.')).toBeInTheDocument()
    // The payload is never written to storage.
    const stored = (storage: Storage) =>
      Object.keys(storage)
        .map((key) => storage.getItem(key) ?? '')
        .join('\n')
    expect(stored(localStorage)).not.toContain(PAYLOAD)
    expect(stored(sessionStorage)).not.toContain(PAYLOAD)

    const createObjectURL = vi.fn(() => 'blob:ics')
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL: vi.fn() }))
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    await user.click(screen.getByRole('button', { name: 'Add to calendar (.ics)' }))
    expect(createObjectURL).toHaveBeenCalledTimes(1)
    expect(click).toHaveBeenCalledTimes(1)
  })

  it('shows no QR code for a cancelled ticket', async () => {
    signIn()
    let qrRequested = false
    server.use(
      http.get(`${API}/api/v1/me/tickets/k1`, () => HttpResponse.json(ticketFixture({ status: 'Cancelled' }))),
      http.get(`${API}/api/v1/tickets/k1/qr`, () => {
        qrRequested = true
        return problem(409, 'The ticket is not valid.', 'ticket-not-valid')
      }),
    )
    renderApp('/app/tickets/k1')
    expect(await screen.findByText('This ticket was cancelled')).toBeInTheDocument()
    expect(screen.queryByTestId('ticket-qr')).not.toBeInTheDocument()
    expect(qrRequested).toBe(false)
  })

  it('says when the ticket is not one of the user’s', async () => {
    signIn()
    server.use(
      http.get(`${API}/api/v1/me/tickets/zzz`, () => problem(404, 'The ticket does not exist.', 'not-found')),
    )
    renderApp('/app/tickets/zzz')
    expect(await screen.findByText('Ticket not found')).toBeInTheDocument()
  })

  it('shows an empty state with a way to find events', async () => {
    signIn()
    server.use(http.get(`${API}/api/v1/me/tickets`, () => HttpResponse.json(pageOf([]))))
    renderApp('/app/tickets')
    expect(await screen.findByText('No tickets yet')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Discover events' })).toHaveAttribute('href', '/app/discover')
  })
})
