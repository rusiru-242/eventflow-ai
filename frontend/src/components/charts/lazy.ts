import { lazy } from 'react'

// Recharts is large (its own `charts` chunk, vite.config.ts): every chart is used through these lazy components, so it
// loads only when a page has something to draw. lazy.test.ts keeps it that way.
const charts = () => import('@/components/charts/dashboard-charts')

export const CountBarChart = lazy(() => charts().then((m) => ({ default: m.CountBarChart })))
export const EventsByStatusChart = lazy(() => charts().then((m) => ({ default: m.EventsByStatusChart })))
export const RegistrationsChart = lazy(() => charts().then((m) => ({ default: m.RegistrationsChart })))
