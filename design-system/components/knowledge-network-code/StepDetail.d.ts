import type { ReactNode } from 'react'
import type { IssueCardRun } from './IssueCard'

/**
 * The selected step's detail: the popup's body for one stop (owner 2026-10-04, option B).
 * Heading and state chip; facts (agent, model, time, cost) as labelled pairs; while running or
 * paused, a raised "now" card with ONE plain sentence and a green live dot; then `children` (what a
 * finished step produced); then the step's events newest first, cut to `STEP_DETAIL_SHOWN` with
 * "Show all N events" (the component owns that toggle). The events sit on the paper, never in a
 * grey sunken box: that read as "ignore this". An event with `detail` is a button: it lights on
 * hover, carries a caret, and opens its detail in place beneath it. One open at a time; the
 * component owns that state too.
 *
 * THE ANSWER BOX (owner 2026-10-04, option A). When `state` is "asks" and `ask` is passed, the
 * "now" card holds the agent's question, with an amber dot, and a box to answer it with a Send
 * button (Ctrl/Cmd+Enter sends; empty cannot be sent). There is NO box while a step runs: a
 * steering box would promise the agent is listening mid-step, and nothing guarantees it is.
 *
 * WHAT THE HOST MUST DO
 * - For a step that needs an answer, pass `ask` with the agent's question, worded as the agent
 *   asked it. `onSend(text)` must post the answer as a COMMENT on the GitHub issue (so the record
 *   lives with the card), hand it to the agent, and resume the step. Then append an event
 *   `{ kind: 'you', text: 'answered', detail: { note: text } }` so the step's history shows it.
 * - Do not also put a Send button in the popup's footer for this state: the box carries it.
 * - For a FAILED step pass `failure`: a plain sentence first, then the raw error lines. Never pass
 *   the raw error as the sentence. `cause` only when the host recognises the error; a guess is
 *   worse than nothing. The footer carries "discard" and "▶ retry <step>", plus "retry from an
 *   earlier step…" when the failed step is not the first.
 * - Pass `events` OLDEST FIRST, as they happened. The component reverses them.
 * - Word `now.sentence` as what the agent is doing, in plain words ("Fixing the 2 failing tests").
 *   Without it the latest event stands in ("editing src/runs/cost.ts"), so passing nothing is safe,
 *   only less helpful.
 * - Put a finished step's product in `children`: the plan, the verdict and comments, files changed,
 *   which checks failed. What each stop holds is tabled in `ideas/popup-body-rig.html`.
 * - Give an event `detail` when there is something behind it worth reading: the test output for
 *   "ran", the diff for "edited", the first lines for "created". Diff lines start with "+" or "-"
 *   and set `diff: true`; the component colours by that first character, so do not strip it.
 * - No middle dots in any field: words and labels only.
 */
export interface StepEvent {
  /** elapsed time into the step, "13:20" */
  at: string
  /** one verb: "read", "created", "edited", "ran", "editing" */
  kind: string
  /** what it acted on: "src/runs/cost.ts", "the tests" */
  text: ReactNode
  /** true when `text` is a file path: set in mono */
  path?: boolean
  /** the result, in words: "2 of 14 failing". Only this part takes the tone */
  outcome?: ReactNode
  tone?: 'bad' | 'good'
  /** right-aligned, quiet: "38 lines" */
  meta?: ReactNode
  /** what is behind the event, opened in place. `lines` is mono, scrolls past
   *  `STEP_EVENT_DETAIL_MAX`; with `diff`, a leading "+" or "-" colours the line */
  detail?: { note?: ReactNode; lines?: string[]; diff?: boolean }
}
export interface StepAsk {
  /** the question, as the agent asked it */
  question: ReactNode
  /** a line under it: why it asks, or the choices it offered */
  context?: ReactNode
  /** who asks: "claude" → "claude asks you" */
  who?: string
  placeholder?: string
  /** the quiet line beside Send; default "Posted on the issue as a comment." */
  where?: ReactNode
  /** called with the trimmed answer. The box then says "Sent" until the step moves on */
  onSend?: (text: string) => void
  /** true while the host is still delivering: shows "Sent" instead of the box */
  sending?: boolean
}
export interface StepFailure {
  /** what failed, in plain words: "git could not ask for a password" */
  sentence: ReactNode
  /** where: "cloning the repo into the working copy, 0:04 in" */
  where?: ReactNode
  /** the error's own lines, verbatim. Mono; scrolls past `STEP_EVENT_DETAIL_MAX` */
  lines?: string[]
  /** the likely cause and what to do, when the host knows it. Omit rather than guess */
  cause?: ReactNode
}
export interface StepDetailProps {
  name: string
  state?: IssueCardRun['state']
  /** the chip's word when not the state's */
  label?: ReactNode
  round?: number
  /** labelled pairs: { label: 'agent', value: 'claude' } */
  facts?: Array<{ label: string; value: ReactNode }>
  /** shown only while running or paused */
  now?: { sentence: ReactNode; sub?: ReactNode }
  /** read only when `state` is "asks": the agent's question and the answer box */
  ask?: StepAsk
  /** read only when `state` is "failed": "what went wrong" in place of "now" */
  failure?: StepFailure
  /** oldest first */
  events?: StepEvent[]
  /** what a finished step produced */
  children?: ReactNode
}
export function StepDetail(props: StepDetailProps): JSX.Element
/** 3 — events shown before "Show all N events". CHOSEN */
export const STEP_DETAIL_SHOWN: number
/** 3 — the answer box's starting height in rows; it can be dragged taller. CHOSEN */
export const STEP_ANSWER_ROWS: number
/** 240 — an opened event's detail scrolls past this height (px). CHOSEN */
export const STEP_EVENT_DETAIL_MAX: number
