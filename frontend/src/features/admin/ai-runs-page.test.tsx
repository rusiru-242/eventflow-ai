import { screen } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { durationLabel } from '@/features/ai/labels'
import { useAuthStore } from '@/stores/auth-store'
import { pageOf } from '@/test/api-fixtures'
import { aiRunDetailFixture } from '@/test/ai-fixtures'
import { API, server } from '@/test/msw-server'
import { renderApp } from '@/test/render'
import { meAs } from '@/test/roles'

describe('AI run monitor', () => {
  it('formats latency', () => {
    expect(durationLabel(850)).toBe('850 ms')
    expect(durationLabel(4250)).toBe('4.3 s')
    expect(durationLabel(95_000)).toBe('1 min 35 s')
  })

  it('shows the latency of a finished run and a dash for one still running', async () => {
    useAuthStore.getState().setSession('access-test', '2030-01-01T00:15:00Z')
    const done = aiRunDetailFixture('e1', { id: 'run-1', eventTitle: 'Finished run', durationMs: 12_400 }).run
    const active = aiRunDetailFixture('e2', {
      id: 'run-2',
      eventTitle: 'Running run',
      status: 'Running',
      finishedAt: null,
      durationMs: null,
    }).run
    server.use(
      meAs('SystemAdministrator'),
      http.get(`${API}/api/v1/notifications/unread-count`, () => HttpResponse.json({ unread: 0 })),
      http.get(`${API}/api/v1/ai/runs`, () => HttpResponse.json(pageOf([done, active]))),
    )
    renderApp('/admin/ai-workflows')

    expect(await screen.findByText('12.4 s')).toBeInTheDocument()
    expect(screen.getAllByText('Latency')).toHaveLength(2)
    expect(screen.getByText('—')).toBeInTheDocument()
  })
})
