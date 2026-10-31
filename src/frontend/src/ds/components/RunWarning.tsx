/* eslint-disable react-refresh/only-export-components -- the port exports the design system's acts and words beside the component, as its module does. */
import type { CSSProperties } from 'react'
import { WarningDialog } from './WarningDialog'

export type RunWarningAct = 'cancel' | 'discard' | 'merge'
export type RunWarningState = 'queued' | 'working' | 'waiting' | 'idle'

export interface RunWarningFacts {
  /** the run's pull request number, or null when it has none */
  pr?: number | null
  /** merge: the base branch the pull request merges into */
  into?: string | null
  /** discard: the run's branch, when it has one and no pull request */
  branch?: string | null
  /** discard: the column the card goes back to (the run's starting column), or null */
  backTo?: string | null
  /** discard: another run of the same card is still under way, so the card stays put */
  heldByOtherRun?: boolean
  /** discard: a line saying the run was discarded will be left on the card */
  writesNote?: boolean
  /** cancel: where the run stands */
  state?: RunWarningState
}

export interface RunWarningWordsResult {
  title: string
  /** short sentences, drawn as one paragraph */
  body: string[]
  /** the act's button label */
  confirm: string
  tone: 'danger' | 'primary'
  /** the keep button's label */
  keep: string
}

/**
 * THE THREE RUN ACTS THAT ASK FIRST (owner 2026-10-15): cancel a run, discard it, merge its pull
 * request. Each one changes GitHub and none can be undone, so each asks in the system's own
 * warning (`WarningDialog`), never the browser's own grey confirm.
 */
export const RUN_WARNING_ACTS: RunWarningAct[] = ['cancel', 'discard', 'merge']

const KEEP = 'keep the run'

/**
 * The words for one act: `{ title, body, confirm, tone, keep }`. `body` is an array of short
 * sentences, drawn as one paragraph. Facts: `pr` (number or null), `into` (the base branch),
 * `branch`, `backTo` (the column a discard returns the card to), `heldByOtherRun`, `writesNote`
 * (a discard leaves a line on the card), and for a cancel
 * `state`: 'queued' | 'working' | 'waiting' (at a person's step) | 'idle' (paused, or between steps).
 *
 * The words are worked out HERE from plain facts about the run, so the board, the grown card and
 * the popup all ask the same question in the same words. The title asks; the body says what
 * happens IF YOU GO AHEAD: it opens "This will …", names every change in one sentence (a discard
 * names the run's own removal first, so the sentence says what discarding IS), then at most two
 * short sentences for what stays or what an exception does. The button says the act again.
 *
 * Cancel is called "keep the run" (or "not yet" for a merge), never "Cancel": the act it guards is
 * itself called cancel in places, and "Cancel" beside "cancel run" reads both ways.
 */
export function RunWarningWords(act: RunWarningAct, facts?: RunWarningFacts): RunWarningWordsResult {
  const f = facts || {}
  const pr = f.pr === undefined || f.pr === null ? null : f.pr
  const draft = pr !== null ? ' and close draft PR #' + pr : ''
  if (act === 'merge') {
    return {
      title: pr !== null ? 'Merge pull request #' + pr + '?' : 'Merge the pull request?',
      body: ['This will merge ' + (pr !== null ? 'PR #' + pr : 'the pull request') + ' into ' + (f.into || 'its base branch') + '.', 'A merge can’t be undone.'],
      confirm: pr !== null ? 'merge PR #' + pr : 'merge',
      tone: 'primary',
      keep: 'not yet',
    }
  }
  if (act === 'discard') {
    const acts = ['remove the run from the app'].concat(pr !== null ? ['close PR #' + pr, 'delete its branch'] : f.branch ? ['delete branch ' + f.branch] : ['delete its working copy'])
    const moves = !!f.backTo && !f.heldByOtherRun
    if (moves) acts.push('move the card back to ' + f.backTo)
    if (f.writesNote) acts.push('leave a note on the card saying a run was discarded')
    const body = ['This will ' + (acts.length > 1 ? acts.slice(0, -1).join(', ') + ' and ' + acts[acts.length - 1] : acts[0]) + '.']
    if (f.backTo && !moves) body.push('The card stays where it is, because another run of it is still going.')
    if (pr !== null) body.push('If PR #' + pr + ' is already merged, nothing on GitHub changes: only the run is removed.')
    return { title: 'Discard this run?', body, confirm: 'discard', tone: 'danger', keep: KEEP }
  }
  const body = f.state === 'queued' ? ['This will take it out of the queue before it starts.']
    : f.state === 'working' ? ['This will stop the agent now' + draft + '.', 'The work it has done so far is kept.']
    : f.state === 'waiting' ? ['This will end the run now instead of waiting for your answer' + (draft ? ',' + draft : '') + '.']
    : ['This will end the run' + draft + '.', 'Nothing is running on it right now.']
  return { title: 'Cancel this run?', body, confirm: 'cancel run', tone: 'danger', keep: KEEP }
}

export interface RunWarningProps extends RunWarningFacts {
  /** default `true` */
  open?: boolean
  /** default 'cancel' */
  act?: RunWarningAct
  /** send the act, then close */
  onConfirm: () => void
  /** keep, Esc, or a click on the scrim: close, nothing else */
  onCancel: () => void
  /** specimen only */
  inline?: boolean
  style?: CSSProperties
}

/**
 * The warning itself. Open it when the button is pressed; send the act ONLY from `onConfirm`;
 * close it in both handlers. Focus and Enter start on the keep button (`cancelDefault`): with one
 * act that cannot be undone there is no safe act to default to, so a hurried Enter changes nothing.
 * Modal over everything (z 80, above the popup's 40 and the header's 41).
 */
export function RunWarning({ open = true, act = 'cancel', pr, into, branch, backTo, heldByOtherRun, writesNote, state, onConfirm, onCancel, inline, style }: RunWarningProps) {
  if (!open) return null
  const w = RunWarningWords(act, { pr, into, branch, backTo, heldByOtherRun, writesNote, state })
  return (
    <WarningDialog inline={inline} style={style} cancelDefault
      title={w.title} body={w.body.join(' ')} cancelLabel={w.keep} onCancel={onCancel}
      actions={[{ label: w.confirm, tone: w.tone, onSelect: onConfirm }]} />
  )
}
