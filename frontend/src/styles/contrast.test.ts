import { describe, expect, it } from 'vitest'
import css from '@/index.css?raw'
import { contrastRatio, oklchToLinearSrgb, readTokens } from '@/styles/contrast'

/** Text pairs: [foreground token, background token]. All must reach 4.5:1 (WCAG 2.1 AA, normal text). */
const TEXT_PAIRS: [string, string][] = [
  ['foreground', 'background'],
  ['card-foreground', 'card'],
  ['popover-foreground', 'popover'],
  ['primary-foreground', 'primary'],
  ['secondary-foreground', 'secondary'],
  ['muted-foreground', 'background'],
  ['muted-foreground', 'muted'],
  ['muted-foreground', 'card'],
  ['accent-foreground', 'accent'],
  ['destructive-foreground', 'destructive'],
  ['destructive', 'background'],
  ['success-foreground', 'success'],
  ['warning-foreground', 'warning'],
  ['info-foreground', 'info'],
  ['primary', 'background'],
  ['sidebar-foreground', 'sidebar'],
  ['sidebar-primary-foreground', 'sidebar-primary'],
  ['sidebar-accent-foreground', 'sidebar-accent'],
  ['status-neutral-foreground', 'status-neutral'],
  ['status-info-foreground', 'status-info'],
  ['status-progress-foreground', 'status-progress'],
  ['status-ai-foreground', 'status-ai'],
  ['status-success-foreground', 'status-success'],
  ['status-warning-foreground', 'status-warning'],
  ['status-danger-foreground', 'status-danger'],
  // Phase 20C: the editorial bands and the text colours used on them and on tinted surfaces.
  ['aqua-foreground', 'aqua'],
  ['aqua-muted', 'aqua'],
  ['tint-foreground', 'tint'],
  ['muted-foreground', 'tint'],
  ['primary', 'tint'],
  ['primary', 'card'],
  ['primary', 'muted'],
  ['primary', 'secondary'],
  ['primary', 'accent'],
  ['ink-foreground', 'ink'],
  ['ink-muted', 'ink'],
  ['ink-accent', 'ink'],
  ['destructive', 'card'],
  ['destructive', 'muted'],
  ['success', 'background'],
  ['success', 'card'],
  ['warning', 'background'],
  ['info', 'background'],
  ['foreground', 'muted'],
  ['foreground', 'accent'],
  ['foreground', 'tint'],
  ['sidebar-primary', 'sidebar'],
  ['muted-foreground', 'sidebar'],
]

/** Non-text pairs (focus ring, WCAG 1.4.11): 3:1. */
const UI_PAIRS: [string, string][] = [
  ['ring', 'background'],
  ['ring', 'card'],
  ['ring', 'tint'],
  ['input', 'background'],
  ['sidebar-ring', 'sidebar'],
]

const light = readTokens(css, ':root,\n.light')
const themes = {
  light,
  dark: { ...light, ...readTokens(css, '.dark') },
}

describe.each(Object.entries(themes))('%s theme tokens', (_theme, tokens) => {
  const value = (name: string) => {
    const v = tokens[name]
    if (!v) throw new Error(`Token --${name} is not defined`)
    return v
  }

  it.each(TEXT_PAIRS)('%s on %s meets 4.5:1', (fg, bg) => {
    expect(contrastRatio(value(fg), value(bg))).toBeGreaterThanOrEqual(4.5)
  })

  it.each(UI_PAIRS)('%s on %s meets 3:1', (fg, bg) => {
    expect(contrastRatio(value(fg), value(bg))).toBeGreaterThanOrEqual(3)
  })
})

describe('contrast maths', () => {
  it('matches known sRGB values', () => {
    expect(contrastRatio('oklch(0 0 0)', 'oklch(1 0 0)')).toBeCloseTo(21, 1)
    // Pure sRGB red (#ff0000 = oklch(0.62796 0.25768 29.2339)) on white is 4.00:1.
    expect(contrastRatio('oklch(0.62796 0.25768 29.2339)', 'oklch(1 0 0)')).toBeCloseTo(4.0, 1)
    expect(oklchToLinearSrgb('oklch(1 0 0)').map((c) => Math.round(c * 1000) / 1000)).toEqual([1, 1, 1])
  })
})
