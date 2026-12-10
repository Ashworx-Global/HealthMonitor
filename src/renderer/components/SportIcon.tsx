import type { ReactElement } from 'react'
/** Small line icons for activity types, drawn inline so they render the same on every OS (no emoji fonts needed). */
export type SportKind = 'cycling' | 'running' | 'swimming' | 'strength' | 'other'

export function sportKind(sport: string): SportKind {
  const s = sport.toLowerCase()
  if (/cycl|bik|ride/.test(s)) return 'cycling'
  if (/run|walk|hik|trail/.test(s)) return 'running'
  if (/swim/.test(s)) return 'swimming'
  if (/train|strength|cardio|fitness|gym/.test(s)) return 'strength'
  return 'other'
}

const paths: Record<SportKind, ReactElement> = {
  cycling: <><circle cx="5" cy="16" r="3.5"/><circle cx="19" cy="16" r="3.5"/><path d="M5 16l4-8h6l4 8M9 8l3 8h-3M14 5h3"/></>,
  running: <><circle cx="14" cy="4.5" r="2"/><path d="M8 21l3-6 3 2v4M11 15l1-5 4 3 3-1M12 10l-4 1-2 3"/></>,
  swimming: <><circle cx="17" cy="6" r="2"/><path d="M3 17c2 1.5 4 1.5 6 0s4-1.5 6 0 4 1.5 6 0M5 13l5-4 3 2 3-2"/></>,
  strength: <path d="M6 7v10M18 7v10M3 10v4M21 10v4M6 12h12"/>,
  other: <path d="M3 12h4l2-5 4 10 2-5h6"/>,
}

export function SportIcon({ sport, size = 14, title }: { sport: string; size?: number; title?: string }) {
  const kind = sportKind(sport)
  return <svg className={`sport-icon sport-${kind}`} width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" role="img" aria-label={title ?? sport}>
    {title && <title>{title}</title>}{paths[kind]}
  </svg>
}
