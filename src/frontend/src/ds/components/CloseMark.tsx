import type { CSSProperties } from 'react'

/** The ×, drawn: a typed glyph sat high in its line box and differed per machine, and a drawn mark is centred by construction at every size. The span is 0.72 of the box, the ink height the text glyph had at the same size. */
export function CloseMark({ size = 10, style }: { size?: number; style?: CSSProperties }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" style={{ display: 'block', flexShrink: 0, ...style }}>
      <path d="M1.7 1.7 10.3 10.3M10.3 1.7 1.7 10.3" />
    </svg>
  )
}
