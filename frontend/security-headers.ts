/**
 * Content Security Policy and security headers for the web app (docs/SECURITY.md §10).
 *
 * - Production builds get the policy as a <meta> tag in index.html, and `vite preview` also sends it, with
 *   the headers a meta tag cannot carry (frame-ancestors, X-Frame-Options, ...), as HTTP headers.
 *   The real host must send the same headers (Phase 19): `productionHeaders()` is the reference.
 * - The dev server relaxes exactly two things for Vite's hot reload: inline scripts (the React Refresh
 *   preamble) and WebSocket connections to the dev server.
 */
export interface CspOptions {
  /** Origin of the EventFlow API (from VITE_API_BASE_URL), allowed in connect-src. */
  apiOrigin: string | null
}

type Directives = Record<string, string[]>

function serialize(directives: Directives): string {
  return Object.entries(directives)
    .map(([name, values]) => [name, ...values].join(' '))
    .join('; ')
}

export function apiOriginFrom(apiBaseUrl: string | undefined): string | null {
  if (!apiBaseUrl) return null
  try {
    return new URL(apiBaseUrl).origin
  } catch {
    throw new Error(`VITE_API_BASE_URL is not a valid URL: ${apiBaseUrl}`)
  }
}

/** http://host → ws://host, https://host → wss://host. */
export function webSocketOrigin(origin: string): string {
  return origin.replace(/^http/, 'ws')
}

function productionDirectives({ apiOrigin }: CspOptions): Directives {
  return {
    'default-src': ["'self'"],
    'script-src': ["'self'"],
    // 'unsafe-inline' for styles only: Radix (scroll lock in dialogs) and sonner (toasts) insert <style>
    // elements at run time, and a static host cannot issue per-request nonces. Scripts stay strict.
    'style-src': ["'self'", "'unsafe-inline'"],
    'img-src': ["'self'", 'data:'],
    'font-src': ["'self'"],
    // The API over HTTPS, and its WebSocket origin for the live notifications hub (/hubs/notifications).
    'connect-src': ["'self'", ...(apiOrigin ? [apiOrigin, webSocketOrigin(apiOrigin)] : [])],
    'object-src': ["'none'"],
    'base-uri': ["'self'"],
    'form-action': ["'self'"],
    'frame-ancestors': ["'none'"],
    'manifest-src': ["'self'"],
    'worker-src': ["'self'"],
  }
}

/** The production policy. */
export function productionCsp(options: CspOptions): string {
  return serialize(productionDirectives(options))
}

/** For the <meta> tag: browsers ignore frame-ancestors there (the host's header carries it). */
export function metaCsp(options: CspOptions): string {
  const directives = productionDirectives(options)
  delete directives['frame-ancestors']
  return serialize(directives)
}

/** Dev server: production policy plus inline scripts (React Refresh) and the HMR WebSocket. */
export function developmentCsp(options: CspOptions & { devServerOrigin: string }): string {
  const directives = productionDirectives(options)
  directives['script-src'] = ["'self'", "'unsafe-inline'"]
  directives['connect-src'] = [...(directives['connect-src'] ?? []), options.devServerOrigin.replace(/^http/, 'ws')]
  return serialize(directives)
}

/** Headers the production host must send (Phase 19); `vite preview` sends them already. */
export function productionHeaders(options: CspOptions): Record<string, string> {
  return {
    'Content-Security-Policy': productionCsp(options),
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'strict-origin-when-cross-origin',
    'X-Frame-Options': 'DENY',
    'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=()',
  }
}
