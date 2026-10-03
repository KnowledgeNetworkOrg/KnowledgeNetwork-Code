import type { ReactNode } from 'react'

/**
 * A notice inside a page — not a dialog (`WarningDialog`), not a toast. A washed box with a
 * hairline in its tone, the tone's mark, an optional title, and the body. It stays until the
 * condition behind it ends.
 *
 * WHAT THE CALLER MUST DO
 * - Pick the tone by MEANING. `info` is a fact the reader should know; `caution` is something
 *   that needs them, or will go wrong if left (a setting pointing at a missing column); `danger`
 *   is something that already went wrong. A port must not choose by the colour it wants.
 * - Pass the machine's text as it came. The body wraps anywhere (`overflowWrap: 'anywhere'`), so
 *   a long path or error stays inside the box — never wrap it in a `nowrap` span.
 * - Leave it out of the page when there is nothing to say. A notice is not a placeholder.
 */
export interface NoticeProps {
  /** what kind of news this is. Default `info`. Each tone has its own mark shape — circle,
   *  triangle, octagon — so they differ without colour. In Knowledge Network Code `caution` is
   *  acorn (owner, 2026-10-03). */
  tone?: 'info' | 'caution' | 'danger'
  /** one short line in the tone's ink, weight 500 ("Could not read the board"). Optional: an info
   *  notice usually opens its body with a bold sentence instead */
  title?: ReactNode
  /** the detail. Wraps anywhere */
  children?: ReactNode
  /** `md` a page-level box, `sm` inside a section or card. Default `md` */
  size?: 'md' | 'sm'
  /** on the box (margin, width) */
  style?: Record<string, string | number>
  [data: string]: unknown
}
/** `role="alert"` for danger, `role="status"` otherwise; `data-notice` carries the tone */
export function Notice(props: NoticeProps): JSX.Element

/** the paint per tone: wash, edge, mark, title and body ink, all as `var(--…)` strings */
export const NOTICE_TONES: Record<'info' | 'caution' | 'danger', { wash: string; edge: string; mark: string; title: string; body: string }>
/** padding, gap and mark size per size. CHOSEN to match the two boxes the host already draws */
export const NOTICE_METRICS: Record<'md' | 'sm', { pad: string; gap: number; mark: number }>
