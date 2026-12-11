/**
 * WCAG 2.1 contrast for OKLCH colours, used by the token contrast test.
 * OKLCH → OKLab → linear sRGB (Björn Ottosson's matrices), clamped to the sRGB gamut, then relative luminance.
 */
export type Rgb = readonly [number, number, number]

const OKLCH = /^oklch\(\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\)$/

/** Linear-light sRGB channels in [0, 1]. Throws for anything that is not an opaque `oklch(L C H)`. */
export function oklchToLinearSrgb(value: string): Rgb {
  const match = OKLCH.exec(value.trim())
  if (!match) throw new Error(`Not an opaque oklch() colour: ${value}`)
  const [l, c, h] = [Number(match[1]), Number(match[2]), Number(match[3])]
  const a = c * Math.cos((h * Math.PI) / 180)
  const b = c * Math.sin((h * Math.PI) / 180)

  const l_ = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3
  const m_ = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3
  const s_ = (l - 0.0894841775 * a - 1.291485548 * b) ** 3

  const clamp = (x: number) => Math.min(1, Math.max(0, x))
  return [
    clamp(4.0767416621 * l_ - 3.3077115913 * m_ + 0.2309699292 * s_),
    clamp(-1.2684380046 * l_ + 2.6097574011 * m_ - 0.3413193965 * s_),
    clamp(-0.0041960863 * l_ - 0.7034186147 * m_ + 1.707614701 * s_),
  ]
}

export function relativeLuminance([r, g, b]: Rgb): number {
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

export function contrastRatio(foreground: string, background: string): number {
  const a = relativeLuminance(oklchToLinearSrgb(foreground))
  const b = relativeLuminance(oklchToLinearSrgb(background))
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)
}

/** Reads `--name: value;` declarations from every top-level block `selector { ... }` (later blocks win). */
export function readTokens(css: string, selector: string): Record<string, string> {
  const text = css.replace(/\r\n/g, '\n')
  // `selector` may span lines, e.g. ':root,\n.light'.
  const tokens: Record<string, string> = {}
  let found = false
  let from = 0
  for (;;) {
    const start = text.indexOf(`\n${selector} {`, from)
    if (start < 0) break
    found = true
    const end = text.indexOf('\n}', start)
    const body = text.slice(text.indexOf('{', start) + 1, end)
    for (const match of body.matchAll(/--([\w-]+):\s*([^;]+);/g)) {
      tokens[match[1] as string] = (match[2] as string).trim()
    }
    from = end
  }
  if (!found) throw new Error(`Block ${selector} not found (css length ${String(text.length)})`)
  return tokens
}

/** `#RRGGBB` for an OKLCH colour (gamut-clamped), e.g. for the Flutter theme in mobile/lib/core/theme. */
export function oklchToHex(value: string): string {
  const encode = (x: number) => (x <= 0.0031308 ? 12.92 * x : 1.055 * x ** (1 / 2.4) - 0.055)
  return `#${oklchToLinearSrgb(value)
    .map((channel) =>
      Math.round(encode(channel) * 255)
        .toString(16)
        .padStart(2, '0')
        .toUpperCase(),
    )
    .join('')}`
}
