import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'

async function fillIn() {
  const user = userEvent.setup()
  await user.type(screen.getByLabelText('Name'), 'Visitor')
  await user.type(screen.getByLabelText('E-mail'), 'visitor@example.test')
  await user.type(screen.getByLabelText('Subject'), 'Tickets')
  await user.type(screen.getByLabelText('Message'), 'When do sales open?')
  return user
}

describe('Contact page', () => {
  it('sends the message anonymously with an empty honeypot and thanks the visitor', async () => {
    let body: Record<string, unknown> | null = null
    let authorization: string | null = 'unset'
    server.use(
      http.post(`${API}/api/v1/contact`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>
        authorization = request.headers.get('Authorization')
        return HttpResponse.json({ status: 'received' }, { status: 202 })
      }),
    )
    renderApp('/contact')
    // The honeypot is out of the tab order and hidden from assistive technology.
    expect(document.getElementById('contact-website')).toHaveAttribute('tabindex', '-1')
    expect(document.getElementById('contact-website')?.parentElement).toHaveAttribute('aria-hidden', 'true')
    const user = await fillIn()
    await user.click(screen.getByRole('button', { name: 'Send message' }))

    expect(await screen.findByText('Thank you, your message has been received.')).toBeInTheDocument()
    expect(body).toEqual({
      name: 'Visitor',
      email: 'visitor@example.test',
      subject: 'Tickets',
      message: 'When do sales open?',
      website: null,
    })
    expect(authorization).toBeNull()
  })

  it('validates before sending and explains the rate limit', async () => {
    server.use(
      http.post(`${API}/api/v1/contact`, () =>
        HttpResponse.json(
          { type: 'urn:eventflow:problems:rate-limited', title: 'Too many requests', status: 429 },
          { status: 429, headers: { 'Content-Type': 'application/problem+json', 'Retry-After': '42' } },
        ),
      ),
    )
    renderApp('/contact')
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Send message' }))
    expect(await screen.findByText('Enter your name.')).toBeInTheDocument()

    await fillIn()
    await user.click(screen.getByRole('button', { name: 'Send message' }))
    expect(await screen.findByText('You have sent several messages. Try again in 42 seconds.')).toBeInTheDocument()
  })
})
