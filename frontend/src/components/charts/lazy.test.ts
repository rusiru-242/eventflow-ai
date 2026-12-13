import { describe, expect, it } from 'vitest'

const sources = import.meta.glob<string>(['/src/**/*.{ts,tsx}', '!/src/**/*.test.*'], {
  query: '?raw',
  import: 'default',
  eager: true,
})

describe('the charts chunk', () => {
  it('is only reached through the lazy components', () => {
    const recharts = Object.keys(sources).filter((path) => /from 'recharts'/.test(sources[path] ?? ''))
    expect(recharts).toEqual(['/src/components/charts/dashboard-charts.tsx'])

    const staticImports = Object.keys(sources).filter((path) =>
      /^import (?!type)[^\n]*from '[^']*dashboard-charts'/m.test(sources[path] ?? ''),
    )
    expect(staticImports).toEqual([])
  })
})
