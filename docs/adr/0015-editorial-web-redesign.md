# 0015. Editorial web redesign: hex tokens, self-hosted fonts, mobile sync

Status: accepted (Phase 20C)

## Context
The web app moves from the indigo/violet "calm SaaS" look to a teal editorial design (public pages: tall display headings, bracketed mono labels, alternating white / aqua / near-black bands; portals: the same tokens in a calmer, denser form). The change is presentation only.

## Decision
- **Tokens stay central** in `frontend/src/index.css` (Phase 04 architecture). Values are now sRGB hex copied from the design token document. Teal text on light surfaces is `#006A6A` (not the brand `#2FA8A8`, which is 3.0:1 on white); aqua `#5FE0E0` is a background only and always carries dark text. `--input` (field border) was darkened to `#7A8C8D` / `#5D7577` for 3:1 against the page. New roles: `aqua`, `tint`, `ink` (+ `-foreground`, `ink-muted`, `ink-accent`) for the public bands.
- **Fonts are self-hosted** from npm (`@fontsource-variable/plus-jakarta-sans`, `@fontsource/playfair-display` italic 500, `@fontsource/red-hat-mono` 500), Latin subset only (Sinhala is not needed yet), `font-display: swap`. Three metric-matched fallback faces (`size-adjust`, `ascent-override`, `descent-override` on Arial / Times New Roman Italic / Courier New) keep the swap from shifting layout. Plus Jakarta Sans is preloaded in `index.html` (Vite rewrites the hashed URL). The CSP is unchanged (`font-src 'self'`).
- **No photos.** The hero, event cards and event detail use CSS-gradient abstract art (`components/art.tsx`); `src/lib/site-config.ts` (`HERO_IMAGE`) is the single swap point for a real hero image.
- **Shared building blocks** (`SectionLabel`, `EditorialHeading`, `AiAssistedPanel`, `selectClass`) replace per-page styling.
- **Mobile sync test.** `mobile-tokens.test.ts` pinned the Flutter palette to the web tokens. The Flutter app still uses the old palette until the mobile UI phase, so the palette-equality tests are skipped while `app_tokens.dart` lacks the new primary (`0xFF006A6A`) and switch on automatically once the mobile app adopts the palette. An always-on test still checks that every mobile palette key exists on the web and that the web primary is the documented teal. The hex values are in `docs/UI_DESIGN_SYSTEM.md` for the mobile phase to copy.

## Consequences
Two skipped tests until the mobile restyle (deliberate, documented). The web bundle carries about 60 kB of fonts (three woff2 files) instead of about 55 kB before. Because contrast is computed from the tokens (`contrast.test.ts`), a token change that drops text below 4.5:1 fails the unit tests.
