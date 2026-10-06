import React from 'react'

/** A magnifying glass — "find a stop" / search. A one-off action icon like `FlagMark`,
 *  `ExpandMark` — drawn because no Unicode glyph at this weight reads as a search
 *  affordance without borrowing 🔍 (an emoji, ruled out everywhere in this system). */
export function FindMark({ size = 12, style }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" style={{ display: 'block', flexShrink: 0, ...style }}>
      <circle cx="5" cy="5" r="3.6" />
      <path d="M7.8 7.8 11 11" />
    </svg>
  )
}
