import { describe, expect, it } from 'vitest'
import dart from '../../../mobile/lib/core/theme/app_tokens.dart?raw'
import css from '@/index.css?raw'
import { oklchToHex, readTokens } from '@/styles/contrast'

/** `static const AppPalette <name> = AppPalette(field: Color(0xFFRRGGBB), ...)` → { field: '#RRGGBB' }. */
function dartPalette(name: 'light' | 'dark'): Record<string, string> {
  const text = dart.replace(/\r\n/g, '\n')
  const start = text.indexOf(`static const AppPalette ${name} = AppPalette(`)
  if (start < 0) throw new Error(`Palette ${name} not found in app_tokens.dart`)
  const body = text.slice(start, text.indexOf(');', start))
  return Object.fromEntries(
    [...body.matchAll(/(\w+): Color\(0xFF([0-9A-F]{6})\)/g)].map((match) => [match[1] ?? '', `#${match[2] ?? ''}`]),
  )
}

const kebab = (name: string) => name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`)

/**
 * Phase 20C restyled the web to the teal "Editorial Event System" (frontend/ only). The Flutter app is restyled in its own
 * phase, so until its light primary is the new deep teal the palette-equality checks below cannot hold and are skipped.
 * They switch on by themselves the moment `app_tokens.dart` carries `#006A6A`; from then on drift fails the build again.
 * The values to copy are what the "web palette for mobile" test prints and docs/UI_DESIGN_SYSTEM.md lists.
 */
const mobileAdoptedNewPalette = dart.includes('Color(0xFF006A6A)')

describe('Flutter tokens', () => {
  const light = readTokens(css, ':root,\n.light')
  const themes = { light, dark: { ...light, ...readTokens(css, '.dark') } }

  it('lists the web palette the mobile app has to adopt (same keys as AppPalette)', () => {
    for (const name of ['light', 'dark'] as const) {
      const palette = dartPalette(name)
      for (const field of Object.keys(palette)) {
        expect(themes[name][kebab(field)], `--${kebab(field)} must stay defined for the mobile palette`).toBeDefined()
      }
    }
    expect(oklchToHex(themes.light.primary ?? '')).toBe('#006A6A')
    expect(oklchToHex(themes.dark.primary ?? '')).toBe('#5FE0E0')
  })

  for (const [name, tokens] of Object.entries(themes) as ['light' | 'dark', Record<string, string>][]) {
    it.skipIf(!mobileAdoptedNewPalette)(`mobile ${name} palette equals the web tokens`, () => {
      const palette = dartPalette(name)
      expect(Object.keys(palette).length).toBeGreaterThanOrEqual(37)
      for (const [field, hex] of Object.entries(palette)) {
        const token = tokens[kebab(field)]
        expect(token, `--${kebab(field)} missing in index.css`).toBeDefined()
        expect(hex, `${name}.${field} should be ${oklchToHex(token ?? '')} (from --${kebab(field)})`).toBe(
          oklchToHex(token ?? ''),
        )
      }
    })
  }

  it('converts OKLCH to sRGB hex correctly', () => {
    expect(oklchToHex('oklch(1 0 0)')).toBe('#FFFFFF')
    expect(oklchToHex('oklch(0 0 0)')).toBe('#000000')
    // Tailwind's indigo-600 is defined as oklch(0.511 0.262 276.966) ≈ #4F39F6.
    expect(oklchToHex('oklch(0.511 0.262 276.966)')).toBe('#4F39F6')
  })
})
