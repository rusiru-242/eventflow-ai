/**
 * Owner-editable site settings (Phase 20C). The landing hero is an abstract teal composition (src/components/art.tsx).
 * To use a real photograph instead, put the file in `frontend/public/` and set its path and size here, e.g.
 * `{ src: '/hero.webp', width: 1920, height: 1080, alt: '' }` (an empty alt for decoration). Nothing else changes.
 */
export interface HeroImage {
  src: string
  width: number
  height: number
  alt: string
}

export const HERO_IMAGE: HeroImage | null = null
