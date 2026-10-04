// Only the scrolling column from the design system's pane module is here; the frame, its header and its grip are not ported.
import type { CSSProperties, ReactNode, Ref } from 'react'

/** How far a scrolling body holds off the pane's top and bottom edges, so the scrollbar's end
 *  arrows clear the rounded corners. One inset serves both ends: a scroller reserves an arrow
 *  square at each end of its gutter, and a pane has a rounded corner at each. */
export const SCROLLER_INSET = 12

/** What a scrollbar takes out of a scrolling box, measured once because it is a fact about the
 *  reader's machine: about 12 under styled bars, 15-17 under unstyled ones, 0 under overlay bars. */
let scrollbarPx: number | null = null
function scrollbarWidth() {
  if (scrollbarPx !== null) return scrollbarPx
  if (typeof document === 'undefined' || !document.body) return 0
  const box = document.createElement('div')
  box.style.cssText = 'position:absolute;top:-9999px;width:100px;height:100px;overflow:scroll'
  document.body.appendChild(box)
  scrollbarPx = box.offsetWidth - box.clientWidth
  document.body.removeChild(box)
  return scrollbarPx
}

/** The room a scrolling column holds off its own right edge, which depends on the bar. A stable
 *  scrollbar gutter reserves the bar's width where the bar has one and nothing where it floats
 *  over the content (Firefox's thin bar, macOS overlay bars, touch), so the room is added only
 *  there. 10 is the drawn thumb's width plus air, not a gutter's. */
const SCROLLBAR_ROOM = 10
function scrollerPadRight() { return scrollbarWidth() > 0 ? 0 : SCROLLBAR_ROOM }

export interface PaneScrollerProps {
  /** which axis scrolls; the other is hidden. Default `y` */
  axis?: 'y' | 'x' | 'both'
  /** the caller's padding and gaps. Not the inset or the overflow: those are the component's */
  style?: CSSProperties
  /** ref to the scrolling element, for scroll restoration and the like */
  forwardRef?: Ref<HTMLDivElement>
  children?: ReactNode
}

/** One scrolling column of a pane's body, carrying `SCROLLER_INSET` so a caller never has to remember it. */
export function PaneScroller({ axis = 'y', style, forwardRef, children }: PaneScrollerProps) {
  // The overlay-bar room, unless the caller has priced its own right padding in.
  const padRight = style && style.paddingRight != null ? style.paddingRight : (axis === 'x' ? 0 : scrollerPadRight())
  return (
    <div ref={forwardRef} data-pane-body="scroller" style={{
      flex: 1, minHeight: 0,
      overflowY: axis === 'x' ? 'hidden' : 'auto',
      overflowX: axis === 'y' ? 'hidden' : 'auto',
      marginTop: SCROLLER_INSET, marginBottom: SCROLLER_INSET,
      ...style,
      paddingRight: padRight,
    }}>{children}</div>
  )
}
