import type { StepState } from './StepStrip'

/**
 * A run as a pipeline: one stop per step, joined left to right — the spine of `CardPopup`. The
 * card itself is the FIRST stop (≡ "the card · what was asked"), so a long issue is read at full
 * width, not in a side column (owner, 2026-10-03). A running or asking stop pulses (an SVG ring,
 * still under reduced motion). `variant="mini"` draws dots only — the grown card's picture, wrapped
 * onto a further row when its dots do not fit, a line staying with the dot after it.
 *
 * IT SCROLLS SIDEWAYS when its stops do not fit (owner 2026-10-04): stops share the width down to
 * `PIPELINE_METRICS.stopMin` (112px), then the row scrolls with no scrollbar. A round arrow button
 * shows at an edge only while there is more that way; a click moves 70% of the visible width. The
 * selected stop is kept in view whenever `selected` changes. The component owns all of this.
 *
 * A STOP IS NEVER WIDER THAN `PIPELINE_METRICS.stopMax` (200px, owner 2026-10-06): a short
 * pipeline sits at its natural size, centred in the band, instead of one stop stretching across it.
 * The component owns this too; do not wrap it in a centring box of your own.
 *
 * A STEP THAT HAS NOT STARTED CANNOT BE CLICKED (owner 2026-10-06): a `state: 'next'` stop is
 * locked (`aria-disabled`, out of the Tab order, no hover), and `onSelect` never fires for it. The component
 * enforces it. Do not select a `'next'` stop yourself, and never build a "not started" detail
 * view: no path reaches one. (A `'next'` stop the host has selected anyway stays enabled and drawn
 * selected, so a selection is never invisible.)
 *
 * WHAT THE HOST MUST DO
 * - BEFORE A RUN, PASS THE STEPS ▶ START WOULD RUN (owner 2026-10-06), never `steps={[]}`. Read them
 *   from the workflow as it stands at that moment (the same list a run copies when it starts), each
 *   `state: 'next'`, named exactly as the run will name them, with `detail` naming who does it as the
 *   current run settings say ("claude", "claude reviews"). Read them fresh each time the popup draws:
 *   change the settings and the stops redraw. Nothing is stored on the card. Once a run starts, draw
 *   the RUN's own steps instead, never the workflow's: the run keeps the list it started with. A
 *   step that loops (review until approved) is ONE stop before the run; its extra rounds appear as
 *   they happen. Without this, a card with no run shows the card stop alone.
 * - Own `selected`. Open on the CURRENT step for a card with a run, on `CARD_STOP` for a card
 *   without one, and keep the reader's choice while the run moves on — never jump them back.
 * - Show the selected stop's detail beside it; the pipeline only reports clicks (`onSelect`).
 * - Give it a box with a definite width (the popup's pipeline band). Inside a shrink-to-fit parent
 *   it takes its full width and never scrolls.
 * - Offer a way back to the current step when another stop is selected ("← back to the current
 *   step"). The pipeline keeps the current stop pulsing so it is never lost.
 */
export interface PipelineStep {
  /** handed back by `onSelect`. Default: `name` */
  key?: string
  /** "plan", "implementation" */
  name: string
  state: StepState
  /** the second line: who and how long, in words ("claude, 14m so far"). Wraps under the name */
  detail?: string
  /** A STEP THAT RUNS AGAIN GETS ITS OWN STOP (owner 2026-10-04): review, implementation ×2,
   *  review ×2… in the order they ran, each with a unique `key`, and `round` 2, 3… on the repeats
   *  so the name says "×2". Never fold rounds into one stop: each round has its own events, time
   *  and cost, and the rail scrolls when they outgrow the width */
  round?: number
}
export interface PipelineProps {
  steps: PipelineStep[]
  /** the selected stop's key; `CARD_STOP` for the card */
  selected?: string
  onSelect?: (key: string) => void
  /** `full` (default) for the popup; `mini` for the grown card — no labels, no card stop, no clicks.
   *  The mini picture wraps onto a further row when its dots do not fit, a line staying with the dot
   *  after it */
  variant?: 'full' | 'mini'
  /** draw the card as the first stop. Default true; ignored by `mini` */
  cardStop?: boolean
  /** the card stop's second line. Default "what was asked" */
  cardLabel?: string
  /** a running stop pulses while true. Default true. Pass false when the run has gone quiet */
  active?: boolean
  style?: Record<string, string | number>
}
export function Pipeline(props: PipelineProps): JSX.Element

/** 22px mark, 2px rail, 12px mini dot, 4px pulse. CHOSEN at the popup's and the grown card's widths.
 *  The full pipeline is ONE continuous rail through every mark, labels centred beneath and free to
 *  wrap; there are no separate links any more (owner 2026-10-04). `stopMin` 112px, CHOSEN: below it
 *  the row scrolls. `stopMax` 200px, CHOSEN: no stop grows past it, so a short pipeline is centred.
 *  `scrollStep` 0.7, CHOSEN: an arrow click moves 70% of the visible width. The mini picture wraps
 *  onto a further row when its dots do not fit, a line staying with the dot after it */
export const PIPELINE_METRICS: { mark: number; rail: number; miniDot: number; pulse: number; stopMin: number; stopMax: number; scrollStep: number }
/** `selected` --surface-press, held on the selected stop; `hover` --surface-hover. No rule under the selected stop */
export const PIPELINE_WASH: { selected: string; hover: string }
/** the card stop's key: `'card'` */
export const CARD_STOP: string
