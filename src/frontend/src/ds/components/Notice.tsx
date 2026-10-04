/* eslint-disable react-refresh/only-export-components -- the port exports the design system's tones and metrics beside the component, as its module does. */
import type { CSSProperties, HTMLAttributes, ReactNode } from 'react'

/** THE THREE TONES, by MEANING, never by hue — a caller says what kind of news this is and the
 *  component picks the paint. Info is pond (the map's "in progress / info" family), caution is
 *  acorn (in Knowledge Network Code acorn means caution — owner, 2026-10-03, option C on
 *  `ideas/acorn-progress-rig.html`), danger is berry. Each tone also has its own SHAPE of mark
 *  (circle, triangle, octagon), so the three can be told apart without colour. */
export const NOTICE_TONES: Record<
  'info' | 'caution' | 'danger',
  { wash: string; edge: string; mark: string; title: string; body: string }
> = {
  info: { wash: 'var(--state-selected-wash)', edge: 'color-mix(in oklab, var(--state-selected) 30%, transparent)', mark: 'var(--state-selected)', title: 'var(--text-1)', body: 'var(--text-1)' },
  caution: { wash: 'var(--accent-walk-wash)', edge: 'var(--border-walk)', mark: 'var(--accent-walk)', title: 'var(--text-walk)', body: 'var(--text-walk)' },
  danger: { wash: 'var(--state-danger-wash)', edge: 'color-mix(in oklab, var(--state-danger) 40%, transparent)', mark: 'var(--state-danger)', title: 'var(--state-danger)', body: 'var(--text-2)' },
}

/** md is a page-level box (the board's "Could not read the board"); sm sits inside a section
 *  (Settings' "This board cannot be read"). CHOSEN to match the two sizes the host already draws. */
export const NOTICE_METRICS: Record<'md' | 'sm', { pad: string; gap: number; mark: number }> = {
  md: { pad: '12px 16px', gap: 12, mark: 18 },
  sm: { pad: '10px 12px', gap: 10, mark: 15 },
}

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

function noticeMark(tone: 'info' | 'caution' | 'danger', size: number) {
  const s: CSSProperties = { width: size, height: size, flex: 'none', marginTop: 1 }
  const p = { fill: 'none', stroke: 'currentColor', strokeWidth: 1.5, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const }
  if (tone === 'info') return <svg viewBox="0 0 16 16" style={s} aria-hidden="true"><circle cx="8" cy="8" r="6.2" {...p} /><path d="M8 7.3v4M8 4.9v.1" {...p} /></svg>
  if (tone === 'caution') return <svg viewBox="0 0 16 16" style={s} aria-hidden="true"><path d="M8 2.2 14.3 13.5H1.7Z" {...p} /><path d="M8 6.5v3.2M8 11.6v.1" {...p} /></svg>
  return <svg viewBox="0 0 16 16" style={s} aria-hidden="true"><path d="M5.5 1.8h5l3.7 3.7v5l-3.7 3.7h-5l-3.7-3.7v-5Z" {...p} /><path d="M8 4.9v3.8M8 10.9v.1" {...p} /></svg>
}

/**
 * A NOTICE INSIDE A PAGE — not a dialog (that is `WarningDialog`), not a toast. A washed box with
 * a hairline in its tone, the tone's mark, an optional title and the body. It lives in the flow
 * of the page and stays until the condition behind it ends.
 *
 * THE BODY WRAPS ANYWHERE. A notice is where a machine's sentence lands — a git error, a file
 * path, an API reply — and those carry words with no break in them. `overflowWrap: 'anywhere'` is
 * on the body here so no caller has to remember it (2026-10-03: a run card's clone error ran out
 * of its card for exactly this reason, KC-006).
 *
 * Danger announces itself (`role="alert"`); info and caution are `role="status"`, read when the
 * reader gets to them.
 */
export function Notice({ tone = 'info', title, children, size = 'md', style, ...rest }: NoticeProps) {
  const t = NOTICE_TONES[tone] || NOTICE_TONES.info
  const m = NOTICE_METRICS[size] || NOTICE_METRICS.md
  return (
    <div role={tone === 'danger' ? 'alert' : 'status'} data-notice={tone} {...(rest as HTMLAttributes<HTMLDivElement>)} style={{
      display: 'flex', alignItems: 'flex-start', gap: m.gap, boxSizing: 'border-box', padding: m.pad,
      borderRadius: 'var(--radius-sm)', border: '1px solid ' + t.edge, background: t.wash,
      fontFamily: 'var(--font-ui)', fontSize: 'var(--fs-body)', lineHeight: 'var(--lh-normal)', ...(style as CSSProperties),
    }}>
      <span style={{ display: 'flex', color: t.mark }}>{noticeMark(tone, m.mark)}</span>
      <div style={{ minWidth: 0, flex: 1, overflowWrap: 'anywhere' }}>
        {title ? <div style={{ fontWeight: 'var(--fw-medium)', color: t.title }}>{title}</div> : null}
        {children ? <div style={{ marginTop: title ? 2 : 0, color: t.body }}>{children}</div> : null}
      </div>
    </div>
  )
}
