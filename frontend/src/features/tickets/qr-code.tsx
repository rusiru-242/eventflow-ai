import { useMemo } from 'react'
import { qrPath } from '@/features/tickets/qr'

const QUIET_ZONE = 4

/**
 * A QR code drawn on the device as inline SVG: no image request, no canvas, no inline script (CSP-safe), and the
 * payload never leaves memory. Always dark on white with a quiet zone, so scanners read it in dark mode too.
 */
export function QrCode({ value, label, className }: { value: string; label: string; className?: string }) {
  const { size, d } = useMemo(() => qrPath(value), [value])
  const box = size + QUIET_ZONE * 2
  return (
    <svg
      role="img"
      aria-label={label}
      viewBox={`${String(-QUIET_ZONE)} ${String(-QUIET_ZONE)} ${String(box)} ${String(box)}`}
      shapeRendering="crispEdges"
      className={className}
      data-testid="ticket-qr"
    >
      <rect x={-QUIET_ZONE} y={-QUIET_ZONE} width={box} height={box} fill="#ffffff" />
      <path d={d} fill="#000000" />
    </svg>
  )
}
