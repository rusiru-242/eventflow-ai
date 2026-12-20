/// <reference types="vitest/config" />
import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv, type Plugin } from 'vite'
import { apiOriginFrom, developmentCsp, metaCsp, productionHeaders } from './security-headers.ts'

const DEV_PORT = 5173

/** Adds the production CSP as a <meta> tag to the built index.html. */
function cspMetaTag(content: string): Plugin {
  return {
    name: 'eventflow-csp-meta',
    apply: 'build',
    transformIndexHtml: () => [
      { tag: 'meta', attrs: { 'http-equiv': 'Content-Security-Policy', content }, injectTo: 'head-prepend' },
    ],
  }
}

/**
 * Emits the production security headers next to the build, for hosts that serve the files themselves:
 * `_headers` (Netlify, Cloudflare Pages and Render's static sites read this shape) and `security-headers.conf` (the nginx gateway
 * image includes it). Same values as `vite preview` sends: security-headers.ts is the one source.
 */
function hostHeaderFiles(headers: Record<string, string>): Plugin {
  return {
    name: 'eventflow-host-headers',
    apply: 'build',
    generateBundle() {
      const lines = Object.entries(headers)
      this.emitFile({
        type: 'asset',
        fileName: '_headers',
        source: `/*\n${lines.map(([name, value]) => `  ${name}: ${value}`).join('\n')}\n/assets/*\n  Cache-Control: public, max-age=31536000, immutable\n`,
      })
      this.emitFile({
        type: 'asset',
        fileName: 'security-headers.conf',
        // $hsts is defined by the gateway's own map (HTTPS only, as seen through the edge's X-Forwarded-Proto).
        source: `${lines.map(([name, value]) => `add_header ${name} "${value}" always;`).join('\n')}\nadd_header Strict-Transport-Security $hsts always;\n`,
      })
    },
  }
}

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_')
  const apiOrigin = apiOriginFrom(env.VITE_API_BASE_URL)
  // The container build sets this: a deployed web app must talk to an https API, never to a localhost default.
  if (mode === 'production' && process.env.EVENTFLOW_REQUIRE_HTTPS_API === '1' && !apiOrigin?.startsWith('https://')) {
    throw new Error('VITE_API_BASE_URL must be the public https URL of the API for a deployed build.')
  }

  return {
    plugins: [
      react(),
      tailwindcss(),
      cspMetaTag(metaCsp({ apiOrigin })),
      hostHeaderFiles(productionHeaders({ apiOrigin })),
    ],
    resolve: {
      alias: {
        '@': path.resolve(import.meta.dirname, './src'),
      },
    },
    build: {
      // Source maps are not published: they would hand the original source to anyone. Errors are read from the (minified) stack
      // plus the commit; keep maps in CI artifacts if debugging production ever needs them (docs/DEPLOYMENT.md).
      sourcemap: false,
      // Never inline assets as data: URLs (fonts would then need font-src data:).
      assetsInlineLimit: 0,
      rolldownOptions: {
        output: {
          // Long-lived vendor chunks: they change less often than app code and keep each chunk small.
          codeSplitting: {
            groups: [
              {
                name: 'react',
                test: /node_modules[\\/](react|react-dom|react-router|react-router-dom|scheduler)[\\/]/,
              },
              { name: 'forms', test: /node_modules[\\/](zod|react-hook-form|@hookform)[\\/]/ },
              { name: 'radix', test: /node_modules[\\/](radix-ui|@radix-ui|@floating-ui)[\\/]/ },
              // Portal-only libraries: the public pages never load them.
              { name: 'signalr', test: /node_modules[\\/]@microsoft[\\/]signalr[\\/]/ },
              { name: 'qrcode', test: /node_modules[\\/](qrcode|dijkstrajs|pngjs|encode-utf8)[\\/]/ },
              // Recharts and what only it uses: loaded with the organizer dashboard's charts, nowhere else.
              {
                name: 'charts',
                test: /node_modules[\\/](recharts|victory-vendor|d3-[a-z-]+|internmap|@reduxjs|redux|redux-thunk|react-redux|reselect|immer|es-toolkit|decimal\.js-light|eventemitter3)[\\/]/,
              },
              { name: 'vendor', test: /node_modules[\\/]/ },
            ],
          },
        },
      },
    },
    server: {
      // Tests read docs/DATABASE_DESIGN.md (src/test/roles.test.ts), which is outside the project root. Only
      // Vitest gets the extra folder; the dev server keeps Vite's default allow list.
      ...(process.env.VITEST ? { fs: { allow: ['.', '../docs'] } } : {}),
      port: DEV_PORT,
      strictPort: true,
      headers: {
        'Content-Security-Policy': developmentCsp({
          apiOrigin,
          devServerOrigin: `http://localhost:${String(DEV_PORT)}`,
        }),
      },
    },
    preview: {
      headers: productionHeaders({ apiOrigin }),
    },
    test: {
      environment: 'jsdom',
      globals: true,
      // The big organizer pages take 2-4 s to render under coverage or a loaded CI runner; 5 s was a flake budget of zero.
      testTimeout: 20000,
      include: ['src/**/*.test.{ts,tsx}'],
      setupFiles: ['./src/test/setup.ts'],
      css: { include: [/src[\\/]index\.css/] },
      env: { VITE_API_BASE_URL: 'http://localhost:5000' },
      coverage: {
        provider: 'v8',
        include: ['src/**/*.{ts,tsx}'],
        exclude: ['src/**/*.test.{ts,tsx}', 'src/test/**', 'src/lib/api/schema.d.ts', 'src/main.tsx'],
        reporter: ['text-summary', 'json-summary'],
        // Floors under the Phase 18 measurement (see docs/TEST_REPORT.md); raise them, never lower them to pass.
        thresholds: { lines: 70, statements: 70, functions: 65, branches: 58 },
      },
    },
  }
})
