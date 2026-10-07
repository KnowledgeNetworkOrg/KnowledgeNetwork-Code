import type { CSSProperties } from 'react'

/** A magnifying glass — "find a stop" / search. A one-off action icon, drawn because no Unicode glyph at this weight reads as a search affordance without borrowing an emoji. */
export function FindMark({ size = 12, style }: { size?: number; style?: CSSProperties }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" style={{ display: 'block', flexShrink: 0, ...style }}>
      <circle cx="5" cy="5" r="3.6" />
      <path d="M7.8 7.8 11 11" />
    </svg>
  )
}
