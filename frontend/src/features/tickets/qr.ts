import { create } from 'qrcode'

/** The dark modules of a QR code as one SVG path (one 1×1 square per module, in module units). */
export function qrPath(text: string): { size: number; d: string } {
  const { modules } = create(text, { errorCorrectionLevel: 'M' })
  let d = ''
  for (let row = 0; row < modules.size; row++) {
    for (let col = 0; col < modules.size; col++) {
      if (modules.get(row, col)) d += `M${String(col)} ${String(row)}h1v1h-1z`
    }
  }
  return { size: modules.size, d }
}
