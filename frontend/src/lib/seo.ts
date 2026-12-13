import { useEffect } from 'react'

export const SITE_NAME = 'EventFlow AI'

export interface PageMeta {
  /** The page's own title; " · EventFlow AI" is appended. */
  title: string
  description?: string | undefined
  /** Open Graph type (event details use "article"; other pages "website"). */
  ogType?: 'website' | 'article'
}

function setMeta(attribute: 'name' | 'property', key: string, content: string | undefined): () => void {
  let element = document.head.querySelector<HTMLMetaElement>(`meta[${attribute}="${key}"]`)
  const created = element === null
  const previous = element?.getAttribute('content') ?? null
  if (content === undefined) return () => undefined
  if (!element) {
    element = document.createElement('meta')
    element.setAttribute(attribute, key)
    document.head.appendChild(element)
  }
  element.setAttribute('content', content)
  const target = element
  return () => {
    if (created) target.remove()
    else if (previous !== null) target.setAttribute('content', previous)
  }
}

/**
 * Sets the document title, the description and the Open Graph tags while the page is shown, and restores the
 * previous values when it unmounts. (A static host serves one index.html, so crawlers that do not run scripts see
 * the defaults in index.html.)
 */
export function usePageMeta({ title, description, ogType = 'website' }: PageMeta): void {
  useEffect(() => {
    const previousTitle = document.title
    const fullTitle = title === SITE_NAME ? title : `${title} · ${SITE_NAME}`
    document.title = fullTitle
    const restore = [
      setMeta('name', 'description', description),
      setMeta('property', 'og:title', fullTitle),
      setMeta('property', 'og:description', description),
      setMeta('property', 'og:type', ogType),
      setMeta('property', 'og:site_name', SITE_NAME),
      setMeta('property', 'og:url', window.location.href),
    ]
    return () => {
      document.title = previousTitle
      for (const undo of restore.reverse()) undo()
    }
  }, [title, description, ogType])
}

/** The first sentence-ish part of a text, for meta descriptions (at most 160 characters). */
export function summarize(text: string | null | undefined, fallback: string): string {
  const clean = (text ?? '').replace(/\s+/g, ' ').trim()
  if (!clean) return fallback
  return clean.length <= 160 ? clean : `${clean.slice(0, 157).trimEnd()}…`
}
