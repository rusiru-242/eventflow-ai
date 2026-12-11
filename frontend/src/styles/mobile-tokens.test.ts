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

describe('Flutter tokens', () => {
  const light = readTokens(css, ':root,\n.light')
  const themes = { light, dark: { ...light, ...readTokens(css, '.dark') } }

  for (const [name, tokens] of Object.entries(themes) as ['light' | 'dark', Record<string, string>][]) {
    it(`mobile ${name} palette equals the web tokens`, () => {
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
