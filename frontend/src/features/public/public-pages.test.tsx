import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { dateParamToUtc, readFilters } from '@/features/public/format'
import { seatsLabel } from '@/features/public/format'
import { problem } from '@/test/auth-fixtures'
import { pageOf, publicEventFixture, publicEventSummaryFixture, publicTicketTypeFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'

const categories = http.get(`${API}/api/v1/event-categories`, () =>
  HttpResponse.json([
    { id: 'c1', name: 'Concert', slug: 'concert', isActive: true },
    { id: 'c2', name: 'Workshop', slug: 'workshop', isActive: true },
  ]),
)

describe('Events page', () => {
  it('reads the filters from the URL, sends them to the API and lists the events with both times', async () => {
    const queries: URLSearchParams[] = []
    server.use(
      categories,
      http.get(`${API}/api/v1/events/public`, ({ request }) => {
        queries.push(new URL(request.url).searchParams)
        return HttpResponse.json(pageOf([publicEventSummaryFixture({ seatsRemaining: 3 })], 1, 12))
      }),
    )
    renderApp('/events?q=jazz&category=concert&from=2027-03-01')

    const card = (await screen.findByRole('link', { name: 'Harbour Jazz Night' })).closest('article') ?? document.body
    expect(within(card).getByText('3 seats left')).toBeInTheDocument()
    expect(within(card).getByText('Colombo')).toBeInTheDocument()
    expect(within(card).getByText(/From LKR\s?1,500\.00/)).toBeInTheDocument()
    expect(within(card).getByText(/GMT\+5:30/)).toBeInTheDocument()
    const sent = queries.at(-1) ?? new URLSearchParams()
    expect(sent.get('q')).toBe('jazz')
    expect(sent.get('category')).toBe('concert')
    expect(sent.get('from')).toBe(dateParamToUtc('2027-03-01'))
    expect(sent.get('pageSize')).toBe('12')
    expect(screen.getByRole('searchbox', { name: 'Search' })).toHaveValue('jazz')
    expect(document.title).toBe('Events · EventFlow AI')
  })

  it('writes a new search to the URL', async () => {
    server.use(
      categories,
      http.get(`${API}/api/v1/events/public`, () => HttpResponse.json(pageOf([], 1, 12))),
    )
    const { router } = renderApp('/events')
    const user = userEvent.setup()

    expect(await screen.findByText('No upcoming events yet')).toBeInTheDocument()
    await user.type(screen.getByRole('searchbox', { name: 'Search' }), 'tech')
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Category' }), 'workshop')
    await user.click(screen.getByRole('button', { name: 'Search' }))

    await waitFor(() => {
      expect(router.state.location.search).toBe('?q=tech&category=workshop')
    })
    expect(await screen.findByText('No events match your search')).toBeInTheDocument()
  })

  it('maps URL filters safely', () => {
    expect(readFilters(new URLSearchParams('page=-3&q=x'))).toMatchObject({ page: 1, q: 'x' })
    expect(dateParamToUtc('not-a-date')).toBeUndefined()
    expect(seatsLabel(0)).toBe('Sold out')
    expect(seatsLabel(1)).toBe('1 seat left')
    expect(seatsLabel(null)).toBeNull()
  })
})

describe('Event details page', () => {
  it('shows ticket types with LKR prices, and a signed-out visitor is sent to sign in and back', async () => {
    server.use(
      http.get(`${API}/api/v1/events/public/harbour-jazz-night`, () =>
        HttpResponse.json(
          publicEventFixture({
            ticketTypes: [
              publicTicketTypeFixture(),
              publicTicketTypeFixture({ id: 't2', name: 'VIP', price: '5000.00', remaining: 0, soldOut: true }),
            ],
          }),
        ),
      ),
    )
    renderApp('/events/harbour-jazz-night')

    expect(await screen.findByRole('heading', { level: 1, name: 'Harbour Jazz Night' })).toBeInTheDocument()
    const tickets = screen.getByRole('list', { name: 'Tickets' })
    expect(within(tickets).getByText(/LKR\s?1,500\.00/)).toBeInTheDocument()
    expect(within(tickets).getByText(/LKR\s?5,000\.00/)).toBeInTheDocument()
    expect(within(tickets).getByText('Sold out')).toBeInTheDocument()
    expect(within(tickets).getByRole('link', { name: 'Sign in to register' })).toHaveAttribute(
      'href',
      '/login?returnTo=%2Fevents%2Fharbour-jazz-night',
    )
    expect(within(tickets).getByRole('link', { name: 'Sign in to join the waitlist' })).toBeInTheDocument()
    expect(screen.getByText('Colombo')).toBeInTheDocument()

    expect(document.title).toBe('Harbour Jazz Night · EventFlow AI')
    expect(document.head.querySelector('meta[property="og:title"]')).toHaveAttribute(
      'content',
      'Harbour Jazz Night · EventFlow AI',
    )
    expect(document.head.querySelector('meta[property="og:type"]')).toHaveAttribute('content', 'article')
    expect(document.head.querySelector('meta[name="description"]')).toHaveAttribute(
      'content',
      'Live jazz by the harbour.',
    )
  })

  it('says when the event does not exist', async () => {
    server.use(http.get(`${API}/api/v1/events/public/nope`, () => problem(404, 'Not found', 'not-found')))
    renderApp('/events/nope')
    expect(await screen.findByText('Event not found')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Browse events' })).toHaveAttribute('href', '/events')
  })
})

describe('Static pages', () => {
  it('features are honest about what is available and what is not', () => {
    renderApp('/features')
    expect(screen.getByRole('heading', { level: 1, name: 'Features' })).toBeInTheDocument()
    expect(screen.getAllByText('Available').length).toBeGreaterThan(3)
    expect(screen.getByText('Coming in Phases 13–17')).toBeInTheDocument()
  })

  it('about explains that agents only propose', () => {
    renderApp('/about')
    expect(screen.getByText(/agents only propose/)).toBeInTheDocument()
    expect(document.title).toBe('About · EventFlow AI')
  })
})
