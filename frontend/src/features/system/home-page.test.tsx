import { screen, within } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { pageOf, publicEventSummaryFixture } from '@/test/api-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'

describe('Home page', () => {
  it('shows the next six public events and says plainly that the AI only proposes', async () => {
    let query = new URLSearchParams()
    server.use(
      http.get(`${API}/api/v1/events/public`, ({ request }) => {
        query = new URL(request.url).searchParams
        return HttpResponse.json(
          pageOf(
            [
              publicEventSummaryFixture(),
              publicEventSummaryFixture({ id: 'e2', slug: 'tech-talk', title: 'Tech Talk' }),
            ],
            1,
            6,
          ),
        )
      }),
    )
    renderApp('/')

    expect(screen.getByRole('heading', { level: 1, name: 'EventFlow AI' })).toBeInTheDocument()
    const upcoming = screen.getByRole('region', { name: 'Upcoming events' })
    expect(await within(upcoming).findByRole('link', { name: 'Harbour Jazz Night' })).toHaveAttribute(
      'href',
      '/events/harbour-jazz-night',
    )
    expect(within(upcoming).getByRole('link', { name: 'Tech Talk' })).toBeInTheDocument()
    expect(query.get('pageSize')).toBe('6')
    // The AI agents exist now: the page must say what they do (propose) and that people decide.
    expect(screen.getByText('AI-assisted planning')).toBeInTheDocument()
    expect(screen.getByText(/They only propose: people approve every change/)).toBeInTheDocument()
    expect(screen.queryByText('Not yet available')).not.toBeInTheDocument()
    expect(document.title).toBe('EventFlow AI')
  })

  it('says so when there are no events yet', async () => {
    server.use(http.get(`${API}/api/v1/events/public`, () => HttpResponse.json(pageOf([], 1, 6))))
    renderApp('/')
    expect(await screen.findByText('No upcoming events yet')).toBeInTheDocument()
  })

  it('shows an error state with retry when the API is unreachable', async () => {
    server.use(http.get(`${API}/api/v1/events/public`, () => HttpResponse.error()))
    renderApp('/')
    expect(await screen.findByRole('alert')).toHaveTextContent('Unable to reach the EventFlow API.')
    expect(screen.getByRole('button', { name: /retry/i })).toBeInTheDocument()
  })
})
