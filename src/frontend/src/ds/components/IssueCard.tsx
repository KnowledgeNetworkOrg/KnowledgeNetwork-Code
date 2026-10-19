/* eslint-disable react-refresh/only-export-components -- the port exports the design system's states, metrics and helpers beside the components, as its module does. */
import { createContext, isValidElement, useContext, useState } from 'react'
import type { CSSProperties, FocusEvent, MouseEvent, ReactNode } from 'react'
import { StepStrip } from './StepStrip'
import type { StepState } from './StepStrip'
import { PillButton } from './PillButton'
import { useClipped } from './IconButton'
import { MatchTitle, matchParts } from './TextInput'
import { SavingLine } from './BoardStates'
import { useNow } from './useNow'
import { LabelName, LabelPaint } from './labelPaint'
import type { IssueLabel } from './labelPaint'

export interface IssueCardRun {
  /** decides the chip: running pond, asks ("needs answer") acorn, paused acorn, failed berry, ready moss, interrupted and cancelled neutral (neither says anything is wrong with the work) */
  state: 'running' | 'asks' | 'paused' | 'failed' | 'interrupted' | 'cancelled' | 'ready' | 'none'
  /** the chip's word when it should not be the state's ("PR #239") */
  label?: string
  /** every step, in order, for the strip */
  steps?: Array<StepState | { name?: string; state: StepState }>
  /** one line, in words: "claude: implementing", "failed at plan: git could not ask for a password". No middle dots.
   *  On a board card, cut to `RUN_LINE_MAX` lines with …; the whole line is its tooltip when a string */
  line?: ReactNode
  /** epoch ms the run started. A running run with it shows a ticking clock at the right end of `line` */
  startedAt?: number
  /** epoch ms of the run's last activity. Without it the run is never called quiet, so a hung run would keep moving */
  lastActivityAt?: number
  /** overrides `QUIET_AFTER_MS` for this run */
  quietAfterMs?: number
}

export interface CardFilter {
  query?: string
  /** pass it when the filter matches more than the title (labels, body) */
  hit?: boolean
}

export interface IssueCardProps {
  /** the issue's number. A draft has none: pass nothing or null, never 0 or '', and the card says "draft" */
  number?: number | null
  /** the card's repository, passed exactly when and as the grown card's is: `RepoLabels(everyRepoOnTheBoard)[thisRepo]` on a board of several repositories, left out on a board of one. Nothing is drawn from it here: it tells a double-click which card it began on, so two repositories' #12 never open each other. Two different values for one card make a double-click across its face and grown card open nothing */
  repository?: string
  title: ReactNode
  /** "P0".."P3", as GitHub has it. Acorn chip */
  priority?: string
  /** "S", "M", "L", as GitHub has it. Pond chip; the chip spells it out ("medium") */
  size?: string
  /** a card with no run passes nothing */
  run?: IssueCardRun
  /** true while any OPEN card blocks this one (done blockers do not count). A card that `waits` on the selected card is blocked whether or not this is passed */
  blocked?: boolean
  /** how this card stands to the SELECTED card. Default `none` (nothing selected) */
  relation?: 'none' | 'selected' | 'blocks' | 'waits' | 'unrelated'
  /** pass it to EVERY card while a filter is on: a match keeps full strength with its words highlighted, a miss fades to `CARD_RELATION.unrelatedOpacity`. Omit when no filter is on */
  filter?: CardFilter
  /** waiting for GitHub after a move: "saving…" at the footer's right. The card stays at full strength and clickable */
  saving?: boolean
  /** the issue is CLOSED, read from GitHub's issue state and never from a column's name: the card is compact and quiet, and `run` is ignored */
  done?: boolean
  /** blockers that reopened while this card ran: with a `run`, one acorn line. Without one the card is simply blocked again */
  reopened?: number[]
  /** roving focus on the board: 0 for the one card in the tab order, -1 for the rest. Default 0 */
  tabIndex?: number
  /** clicking a card grows it. A card with this lights on hover and keyboard focus; without it the card is inert */
  onClick?: (e: unknown) => void
  /** A double-click opens the card, on the face or the grown card alike: pass the same open the
   *  grown card's `onOpen` calls, and make it leave the card GROWN (set the grown number, then
   *  open the popup), since the first click of the double-click has already grown this card, or
   *  shrunk it if it was grown. It fires once, and only for the card the double-click began on:
   *  if the first click moved the cards and the second lands on another card, nothing opens. The
   *  second press selects no word. Clicks past the second do nothing */
  onOpen?: (e: unknown) => void
  style?: Record<string, string | number>
}

/** The status chip per run state: running pond, needs-answer acorn (caution in this app), failed
 *  berry, ready-to-judge moss, no runs neutral. `done` is a closed issue, neutral at every size.
 *  `label` is the word the chip says when the caller gives none. */
export const RUN_CHIP: Record<'running' | 'asks' | 'paused' | 'failed' | 'interrupted' | 'cancelled' | 'ready' | 'none' | 'done', { wash: string; ink: string; label: string }> = {
  running: { wash: 'var(--state-selected-wash)', ink: 'var(--pond-600)', label: 'running' },
  asks: { wash: 'var(--accent-walk-wash)', ink: 'var(--text-walk)', label: 'needs answer' },
  paused: { wash: 'var(--accent-walk-wash)', ink: 'var(--text-walk)', label: 'paused' },
  failed: { wash: 'var(--state-danger-wash)', ink: 'var(--state-danger)', label: 'failed' },
  interrupted: { wash: 'var(--surface-sunken-2)', ink: 'var(--text-2)', label: 'interrupted' },
  cancelled: { wash: 'var(--surface-sunken-2)', ink: 'var(--text-2)', label: 'cancelled' },
  ready: { wash: 'var(--accent-primary-wash)', ink: 'var(--accent-primary-ink)', label: 'ready to judge' },
  none: { wash: 'var(--surface-sunken-2)', ink: 'var(--text-2)', label: 'no runs yet' },
  done: { wash: 'var(--surface-sunken)', ink: 'var(--text-2)', label: 'done' },
}

/** Hover and keyboard focus, held in state: an inline style beats a stylesheet's `:hover`, so
 *  every button here keeps the system's hover recipe in state instead. */
export function useLit(disabled?: boolean) {
  const [h, setH] = useState(false), [f, setF] = useState(false)
  const on = !disabled && (h || f)
  return [on, {
    onMouseEnter: () => setH(true), onMouseLeave: () => setH(false),
    onFocus: (e: FocusEvent<HTMLElement>) => setF(typeof e.currentTarget.matches !== 'function' || e.currentTarget.matches(':focus-visible')), onBlur: () => setF(false),
  }] as const
}

/** A text link inside a card ("Change…"). Lit: underlined, with the colour unchanged. */
export function CardLink({ onClick, children, style }: { onClick?: () => void; children?: ReactNode; style?: Record<string, string | number> }) {
  const [lit, ev] = useLit(false)
  return <button type="button" onClick={onClick} {...ev} style={{ border: 0, background: 'none', padding: 0, font: '500 12px var(--font-ui)', color: 'var(--text-accent)', cursor: 'pointer', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, ...(style as CSSProperties) }}>{children}</button>
}

/** The selected card's ring is a soft brown ring with a halo and a lift: pond would read as "running", and a flat ring was hard to find on a busy board. `shadow` is the whole box-shadow. */
export const CARD_SELECTED: { ring: string; shadow: string } = { ring: 'var(--border-frame)', shadow: '0 0 0 1px var(--border-frame), 0 0 0 5px rgba(53, 49, 42, 0.10), var(--lift-2)' }

/** A card whose run needs an answer is tinted amber across its whole face, so it is found from across the board: only `asks`, and only while the run is in that state, so ready to judge and failed stay white and nothing remembers "seen". `faceLit`/`edgeLit` are its hover and focus; `chip` is white because a chip's own acorn-50 wash is the face's colour and would vanish. `IssueCard` and `GrownCard` draw it themselves; the host passes nothing. */
export const CARD_ASKS: { face: string; faceLit: string; edge: string; edgeLit: string; chip: string } = { face: 'var(--acorn-50)', faceLit: 'var(--acorn-100)', edge: 'var(--acorn-200)', edgeLit: 'var(--acorn-300)', chip: 'var(--surface-raised)' }
/** True inside a card drawn on `CARD_ASKS.face`: a chip whose wash is the face's own acorn-50 (needs answer, priority, blocked) turns white by itself, so no caller can forget one. */
export const CardTint = createContext(false)

/** The dot before a card's number is which GROUP the card is in, as a traffic light, and the pill
 *  beside it says exactly what: green going and nothing for you, amber your turn, red stopped
 *  (red means "cannot move", not "broken"), a hollow ring not started. Blue was not used because
 *  pond beside moss could not be told apart at 7px. */
export const STATUS_GROUP: Record<string, 'go' | 'you' | 'stop' | 'none'> = { running: 'go', asks: 'you', paused: 'you', ready: 'you', failed: 'stop', interrupted: 'none', cancelled: 'none', blocked: 'stop', none: 'none', done: 'none' }
export const STATUS_DOT: Record<'go' | 'you' | 'stop' | 'none', { fill?: string; ring?: string }> = {
  go: { fill: 'var(--accent-primary)' },
  you: { fill: 'var(--accent-walk)' },
  stop: { fill: 'var(--state-danger)' },
  none: { ring: 'var(--border-strong)' },
}

/** The card's number, or "draft" when it has none: a draft has no issue yet, and a bare "#" read as
 *  a fault. Set inside the number's mono run, the word itself in the UI font so it reads as a word,
 *  not a code. Every place that prints a card's number draws this. */
export function CardNumber({ number }: { number?: number | null }) {
  if (number == null) return <span data-draft="" style={{ fontFamily: 'var(--font-ui)', fontStyle: 'italic' }}>draft</span>
  return <>#{number}</>
}

/** The status dot, 7px, set inside the number's own text run so it shares its baseline.
 *  `state` is a run state, `'blocked'` or `'done'`; anything else draws as not started. */
export function StatusDot({ state = 'none', title }: { state?: string; title?: string }) {
  const p = STATUS_DOT[STATUS_GROUP[state] || 'none']
  return <span role={title ? 'img' : undefined} aria-label={title} aria-hidden={title ? undefined : true} style={{ display: 'inline-block', boxSizing: 'border-box', width: 7, height: 7, borderRadius: '50%', marginRight: 5, verticalAlign: 'middle', position: 'relative', top: -1, background: p.fill || 'transparent', border: p.ring ? '1.5px solid ' + p.ring : 'none' }} />
}

/** A run that has done nothing for this long is quiet: its sweep stops, its clock freezes and the
 *  card says "quiet for 6m" in acorn. 3 minutes is chosen: longer than an ordinary pause between
 *  tool calls, short enough that a hung run is noticed while it still matters. */
export const QUIET_AFTER_MS = 180000

function clock(ms: number) {
  const s = Math.max(0, Math.floor(ms / 1000)), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), ss = s % 60
  const two = (n: number) => String(n).padStart(2, '0')
  return h ? h + ':' + two(m) + ':' + two(ss) : m + ':' + two(ss)
}
/** Is this running run quiet at `now`? */
export function runIsQuiet(run: IssueCardRun | undefined, now: number) {
  return !!(run && run.state === 'running' && run.lastActivityAt && now - run.lastActivityAt >= (run.quietAfterMs || QUIET_AFTER_MS))
}

/**
 * The run's ticking clock: elapsed time since `startedAt`, in tabular figures so it does not
 * jitter. When the run goes quiet it stops counting and says "quiet for 6m" in acorn instead. A
 * changing number is not motion, so it keeps counting under reduced motion.
 */
export function RunClock({ run }: { run?: IssueCardRun }) {
  const startedAt = run && run.state === 'running' ? run.startedAt : undefined
  const now = useNow(!!startedAt)
  if (!run || !startedAt) return null
  if (runIsQuiet(run, now) && run.lastActivityAt) return <span style={{ color: 'var(--text-walk)', fontWeight: 600, whiteSpace: 'nowrap' }}>quiet for {Math.floor((now - run.lastActivityAt) / 60000)}m</span>
  return <span style={{ fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap' }}>{clock(now - startedAt)}</span>
}

/** What a card looks like while ANOTHER card is selected: `unrelated` fades to 0.22, chosen below
 *  `--opacity-disabled` (0.35) so a greyed blocked card, solid with a dashed edge, can never read
 *  as a faded one. */
export const CARD_RELATION = { unrelatedOpacity: 0.22 }

/** A stop sign and its words, the one mark a blocked card wears (a padlock read as a printer at 9px).
 *  The octagon stands on the text's baseline and reaches its ascenders, which is why it is 9px,
 *  baseline-aligned, with its drawing shifted 0.6 units down inside the viewBox so the ink, not the box, sits on the line. */
export function BlockedMark({ children = 'blocked' }: { children?: ReactNode }) {
  return (
    <span style={{ display: 'inline-flex', alignItems: 'baseline', gap: 4, fontSize: 11, lineHeight: 1, fontWeight: 500, color: 'var(--text-2)', whiteSpace: 'nowrap' }}>
      <svg width="9" height="9" viewBox="0 -0.6 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" aria-hidden="true" style={{ display: 'block', flex: 'none' }}><polygon points="4.2,1.8 7.8,1.8 10.4,4.4 10.4,8 7.8,10.6 4.2,10.6 1.6,8 1.6,4.4" strokeLinejoin="round" /><path d="M4.2 6.2h3.6" strokeLinecap="round" /></svg>
      {children}
    </span>
  )
}

export function RunChip({ state = 'none', label }: { state?: IssueCardRun['state'] | 'done'; label?: ReactNode }) {
  const p = RUN_CHIP[state] || RUN_CHIP.none
  const onTint = useContext(CardTint) && p.wash === 'var(--accent-walk-wash)'
  return <span style={{ fontSize: 11, fontWeight: 500, padding: '1px 6px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: onTint ? CARD_ASKS.chip : p.wash, color: p.ink }}>{label || p.label}</span>
}

/** The run's line on a board card stops at this many lines and ends in …; the whole line is its
 *  tooltip and is in the grown card. 2 is chosen: room for a failure's reason, not its path. */
export const RUN_LINE_MAX = 2

/** A board card's title stops at this many lines and ends in …; hovering a cut title shows it
 *  whole (measured, never by length). 3 is chosen: most titles fit in two at 250px, so three cuts only the long ones. */
export const TITLE_LINE_MAX = 3

/**
 * The app's run as the card draws it. The app's `Run` has seven states and seven step states and
 * the card has five and five; the mapping is code here so the face, the grown card and the popup
 * cannot map it three ways. Reads only `state`, `currentPosition`, `steps[].state` and
 * `steps[].performer`.
 */
export function CardStepState(runState: string, step: { state: string; performer?: string } | null | undefined): StepState {
  const s = step && step.state
  const ended = runState === 'Failed' || runState === 'Interrupted' || runState === 'Cancelled'
  if (s === 'Succeeded') return 'done'
  if (s === 'FixRequested') return 'fix'
  if (s === 'Running') return step?.performer === 'Person' ? 'asks' : 'running'
  if (s === 'Paused') return 'paused'
  if (s === 'Failed') return 'failed'
  if (s === 'Interrupted' || s === 'Cancelled') return 'cancelled'
  if (s === 'Waiting' && ended) return 'skipped'
  return 'next'
}
/** Null means there is no run to draw. A failed, interrupted or cancelled run stays, sharing one footer but not one chip. */
export function CardRunState(run: { state: string; currentPosition?: number | null; steps?: { state?: string; performer?: string }[] } | null | undefined): 'running' | 'asks' | 'paused' | 'failed' | 'interrupted' | 'cancelled' | 'ready' | null {
  if (!run) return null
  const steps = run.steps || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  if (run.state === 'Failed') return 'failed'
  if (run.state === 'Interrupted') return 'interrupted'
  if (run.state === 'Cancelled') return 'cancelled'
  if (run.state === 'Paused') return 'paused'
  if (cur && cur.performer === 'Person' && (run.state === 'Idle' || cur.state === 'Running')) return 'asks'
  if (run.state === 'Finished') return 'ready'
  return 'running'
}

/** The fields `CardRunOf` reads from the app's run. */
export interface CardRunRef {
  state: string
  cardNumber?: number | null
  repository?: string | null
  startedAt?: string | number | null
}

/** The run a card draws: of the app's runs, the newest by `startedAt` that belongs to this card (by `repository` and `cardNumber`), in any state, since a cancelled run stays on its card until it is discarded; null for none, for a draft, and for a card with no `repository`. */
export function CardRunOf<T extends CardRunRef>(card: { number?: number | null; repository?: string | null }, runs: readonly T[]): T | null {
  if (!card || card.number == null || card.repository == null || !runs || !runs.length) return null
  let best: T | null = null, bestAt = -Infinity
  for (const r of runs) {
    if (!r || r.cardNumber !== card.number) continue
    if (r.repository !== card.repository) continue
    const at = r.startedAt ? new Date(r.startedAt).getTime() || 0 : 0
    if (!best || at > bestAt) { best = r; bestAt = at }
  }
  return best
}

/** An avatar's diameter. 20 is chosen: one line of the card's 12px meta text with its air. */
export const ASSIGNEE_AVATAR = 20
export function AssigneeAvatarUrl(login: string) { return 'https://github.com/' + encodeURIComponent(login) + '.png?size=' + ASSIGNEE_AVATAR * 2 }
function Avatar({ login, src }: { login: string; src?: string }) {
  const [broken, setBroken] = useState(false)
  const n = ASSIGNEE_AVATAR
  return (
    <span title={login} style={{ userSelect: 'none', WebkitUserSelect: 'none', width: n, height: n, flex: 'none', boxSizing: 'border-box', borderRadius: '50%', overflow: 'hidden', border: '1px solid var(--border-hair)', background: 'var(--surface-sunken-2)', color: 'var(--text-3)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      {broken ? <PersonMark size={11} /> : <img src={src || AssigneeAvatarUrl(login)} alt={login} width={n} height={n} onError={() => setBroken(true)} draggable={false} style={{ display: 'block', width: '100%', height: '100%', objectFit: 'cover' }} />}
    </span>
  )
}
/** 3 is chosen: three plus the count leave the run chip its room on the narrowest column, where four avatars would push minimize out of the card. */
export const ASSIGNEE_MAX = 3
/** Who the issue is assigned to, with no text: one GitHub avatar per assignee, 20px circles, the login as tooltip and alt; the row reads "assigned to …" to assistive tech. Only the expanded card and the popup draw it. `max` caps the row at that many avatars, then a "+N" pill whose tooltip lists the rest, so a narrow column keeps minimize inside the card; the label still names everyone. Without it every avatar is drawn, wrapping. */
export function CardAssignees({ names = [], avatars, max }: { names?: string[]; avatars?: Record<string, string>; max?: number }) {
  if (!names || !names.length) return null
  const over = max != null && max > 0 && names.length > max ? names.slice(max) : []
  const shown = over.length && max != null ? names.slice(0, max) : names
  return <div data-assignees="" role="group" aria-label={'assigned to ' + names.join(', ')} style={{ display: 'flex', flexWrap: over.length ? 'nowrap' : 'wrap', gap: 4, alignItems: 'center' }}>{shown.map((l) => <Avatar key={l} login={l} src={avatars && avatars[l]} />)}{over.length ? <span data-assignees-more="" title={over.join(', ')} aria-hidden="true" style={{ userSelect: 'none', WebkitUserSelect: 'none', flex: 'none', boxSizing: 'border-box', height: ASSIGNEE_AVATAR, minWidth: ASSIGNEE_AVATAR, padding: '0 5px', borderRadius: ASSIGNEE_AVATAR / 2, border: '1px solid var(--border-hair)', background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontSize: 11, fontWeight: 500, display: 'flex', alignItems: 'center', justifyContent: 'center', fontVariantNumeric: 'tabular-nums' }}>+{over.length}</span> : null}</div>
}

/** The person mark, drawn: a head and a shoulders arc. 12px, 1.4 stroke, `currentColor`. */
export function PersonMark({ size = 12 }: { size?: number }) {
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" style={{ display: 'block' }}><circle cx="6" cy="4" r="2.2" /><path d="M1.8 10.8a4.2 4.2 0 0 1 8.4 0" /></svg>
}

/** A blocker that reopened while this card ran. "Blocked" shows only when a card has no run, so a
 *  card whose blocker came back mid-run would otherwise say nothing. The run is not stopped:
 *  whether its work still holds is the reader's call. */
export function ReopenedLine({ numbers = [] }: { numbers?: number[] }) {
  if (!numbers.length) return null
  const list = numbers.map((n) => '#' + n)
  const words = list.length === 1 ? list[0] : list.slice(0, -1).join(', ') + ' and ' + list[list.length - 1]
  return <div role="status" style={{ display: 'flex', alignItems: 'baseline', gap: 6, fontSize: 11.5, lineHeight: 1.4, color: 'var(--text-walk)', overflowWrap: 'anywhere' }}><span aria-hidden="true" style={{ flex: 'none', width: 6, height: 6, borderRadius: '50%', background: 'var(--accent-walk)', position: 'relative', top: -1 }} />{words} reopened while this ran.</div>
}

/** A done card is quieter and, on the board, compact: just its dot, number and a title of this
 *  many lines, with no chips and no strip, because the Done column is the longest and the least
 *  read. Its text takes `--text-2` at all three sizes (`--text-3` did not pass 4.5:1 on the white
 *  card), so opening it never changes its colours. No tint: green means going. */
export const DONE_TITLE_LINES = 1

/** One line above the board when a filter matches nothing, since every card has faded and the board would otherwise look broken. The host shows it only while a filter is on and no card matches. */
export function NoMatchNote({ query, onClear }: { query: string; onClear?: () => void }) {
  return (
    <div role="status" style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap', padding: '10px 14px', border: '1px solid var(--border-rule)', borderRadius: 12, background: 'var(--surface-raised)', fontFamily: 'var(--font-ui)', fontSize: 13.5, color: 'var(--text-1)' }}>
      <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>No cards match <b style={{ fontWeight: 600 }}>“{query}”</b>.</span>
      <span style={{ fontSize: 12.5, color: 'var(--text-2)', marginRight: 'auto' }}>The filter looks in titles and labels.</span>
      <PillButton size="sm" onClick={onClear}>clear filter</PillButton>
    </div>
  )
}

/** What a running card's line says each step is doing, after the agent's name ("claude: implementing"). A step not listed shows its own name. */
export const STEP_VERB: Record<string, string> = { plan: 'planning', 'plan-review': 'reviewing the plan', implementation: 'implementing', review: 'reviewing', check: 'checking', delivery: 'opening the pull request' }

/** The word a size chip says for GitHub's Size value. A value not listed is shown as given. */
export const SIZE_WORD: Record<string, string> = { XS: 'extra small', S: 'small', M: 'medium', L: 'large', XL: 'extra large' }

export function CardChip({ tone = 'plain', quiet = false, children }: { tone?: 'priority' | 'size' | 'blocked' | 'plain'; /** a closed card's chips: neutral sunken wash and `--text-2` ink whatever the tone */ quiet?: boolean; children?: ReactNode }) {
  const onTint = useContext(CardTint)
  // A host (or an editor) may wrap the letter in one element, so read through a single text child.
  const inner = isValidElement<{ children?: ReactNode }>(children) ? children.props.children : null
  const raw = typeof children === 'string' ? children : typeof inner === 'string' ? inner : null
  const shown = tone === 'size' && raw && SIZE_WORD[raw.trim().toUpperCase()] ? SIZE_WORD[raw.trim().toUpperCase()] : children
  const t = tone === 'priority' ? ['var(--accent-walk-wash)', 'var(--text-walk)'] : tone === 'size' ? ['var(--state-selected-wash)', 'var(--text-2)'] : tone === 'blocked' ? ['var(--accent-walk-wash)', 'var(--text-walk)'] : ['var(--surface-sunken-2)', 'var(--text-2)']
  if (quiet) { t[0] = 'var(--surface-sunken)'; t[1] = 'var(--text-2)' }
  if (onTint && t[0] === 'var(--accent-walk-wash)') t[0] = CARD_ASKS.chip
  return <span style={{ fontSize: 11, fontWeight: 500, padding: '1px 5px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: t[0], color: t[1] }}>{shown}</span>
}

/** A label chip's side padding, 5, chosen. Exported so a row of chips under text can hang left by
 *  it and put the chip's text on the text's edge (`CardWhere`, owner 2026-10-15). */
export const LABEL_CHIP_PAD = 5
/** A light wash with ink in the hue: a label is a tag, and must not out-shout the run chip or ▶ run. */
export function LabelChip({ label, quiet = false }: { label: IssueLabel; /** neutral wash and ink. Not for a done card: a closed card keeps its labels in their colours */ quiet?: boolean }) {
  const name = LabelName(label)
  if (!name) return null
  const p = quiet ? { hue: null, wash: 'var(--surface-sunken)', ink: 'var(--text-2)' } : LabelPaint(label)
  return <span data-label-hue={p.hue || undefined} style={{ fontSize: 11, fontWeight: 500, padding: '1px ' + LABEL_CHIP_PAD + 'px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: p.wash, color: p.ink }}>{name}</span>
}

/** The blocked status is outlined, not filled: a filled chip read too loud for a state that asks
 *  nothing of you, and a hairline shows on a white card and a greyed one alike. No count: which cards, and how many, is the grown card's job. */
function BlockedStatus() {
  return <span style={{ display: 'inline-flex', alignItems: 'center', boxSizing: 'border-box', height: 18, padding: '1px 6px 0', borderRadius: 5, border: '1px solid var(--border-rule)', userSelect: 'none', WebkitUserSelect: 'none' }}><BlockedMark /></span>
}

/**
 * Does this card match the filter? `filter.hit` if given, else the title contains `filter.query`.
 * True when there is no filter. Under a filter no ring marks a match, because every hue on this
 * board already has a meaning.
 */
export function CardFilterHit(title: unknown, filter?: CardFilter) {
  if (!filter) return true
  if (typeof filter.hit === 'boolean') return filter.hit
  return !filter.query || (typeof title === 'string' && !!matchParts(title, filter.query))
}

/* A double-click opens the card it began on. The first click grows or shrinks a card, and the cards
   round it move, so the second click can land on a DIFFERENT card: that one is ignored. The record
   is shared by `IssueCard` and `GrownCard`, because one card's face and its grown card are different
   elements: the second click of a double-click usually lands on the other one. Clicks past the
   second (a triple click) do nothing. No timer: the first click acts at once. EVERY first click
   anywhere clears the record first (a capture listener on window, which runs before React's), so
   only a first click that landed on a card can arm it: double-clicking minimize, stop run or the
   board's background never opens the card that moved under the pointer. THE RECORD IS THE
   REPOSITORY AND THE NUMBER TOGETHER: one board can show several repositories, and two of them can
   each have a #12. The same pair `CardRunOf` and `NeedsYouItems` key by. A draft (no number) is
   keyed by its title, marked as a draft so a draft titled "#12" never matches card #12. */
export function cardKey(repository: string | undefined, number: number | null | undefined, title: ReactNode) {
  return number != null ? (repository || '') + '#' + number : typeof title === 'string' ? 'draft:' + title : title
}
let lastCardClick: unknown = null
if (typeof window !== 'undefined') window.addEventListener('click', (e) => { if (e.detail === 1) lastCardClick = null }, true)
export function cardClick(e: MouseEvent, key: unknown, single?: (e: MouseEvent) => void, open?: (e: MouseEvent) => void) {
  if (e.detail >= 2) {
    if (e.detail === 2 && open && lastCardClick === key) { lastCardClick = null; const s = typeof window !== 'undefined' && window.getSelection && window.getSelection(); if (s) s.removeAllRanges(); open(e) }
    return
  }
  lastCardClick = key
  if (single) single(e)
}
/* The second press of a double-click selects no word: the card opens instead. */
export function cardPressNoWord(e: { detail: number; preventDefault: () => void }) { if (e.detail >= 2) e.preventDefault() }

/**
 * A card on the board, at the balanced level: number and status on top (the run's chip, or
 * "blocked" with a stop sign), the title, the run's strip and one line when it has a run, and
 * priority and size as the footer. Everything else is a click away (`GrownCard`, then `CardPopup`).
 *
 * While another card is selected, `relation` says how this one stands to it, with no words (the
 * host's arrows carry the direction): `waits` greys the card, because a card that waits is
 * blocked; `blocks` stays as it is; `unrelated` fades it. A card with `onClick` lights on hover
 * and keyboard focus (face one step, edge to `--border-strong`, nothing moves), and a greyed
 * waiting card lights too, since it opens like any card.
 *
 * A double-click opens it, here or on its grown card (`onOpen`); the first click still grows it.
 * The second press selects no word. A click that ends a text selection inside the card does not
 * open it, since the card's text can be selected and copied.
 */
export function IssueCard({ number, repository, title, priority, size, run: runProp, blocked = false, relation = 'none', filter, saving = false, done = false, reopened = [], tabIndex, onClick, onOpen, style }: IssueCardProps) {
  const run = done ? undefined : runProp
  const miss = !CardFilterHit(title, filter)
  const titleClip = useClipped<HTMLDivElement>(typeof title === 'string' ? title : null)
  const shownTitle = filter && filter.query && typeof title === 'string' && !miss ? <MatchTitle text={title} match={filter.query} /> : title
  const waits = relation === 'waits'
  const isBlocked = !run && (blocked || waits)
  const [lit, litEv] = useLit(!onClick)
  const sel = relation === 'selected'
  const asks = !!(run && run.state === 'asks') && !waits
  const now = useNow(!!(run && run.state === 'running' && run.lastActivityAt))
  const quiet = runIsQuiet(run, now)
  // A click that ends a text selection inside the card does not open it: the card's text can be selected and copied. Keys still open it.
  const click = onClick || onOpen ? (e: MouseEvent<HTMLDivElement>) => { const s = typeof window !== 'undefined' && window.getSelection && window.getSelection(); if (e.detail < 2 && s && !s.isCollapsed && e.currentTarget.contains(s.anchorNode)) return; cardClick(e, cardKey(repository, number, title), onClick, onOpen) } : undefined
  return (
    <CardTint.Provider value={asks}>
    <div role={onClick ? 'button' : undefined} tabIndex={onClick ? (tabIndex == null ? 0 : tabIndex) : undefined} onClick={click} onMouseDown={onOpen ? cardPressNoWord : undefined}
      onKeyDown={onClick ? (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onClick(e) } } : undefined}
      {...(onClick ? litEv : undefined)} data-lit={lit ? '' : undefined}
      data-board-card="" data-relation={relation} style={{
        boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 7, padding: '10px 11px', borderRadius: 12,
        fontFamily: 'var(--font-ui)', cursor: onClick ? 'pointer' : 'default',
        background: waits ? (lit ? 'linear-gradient(var(--surface-hover), var(--surface-hover)) var(--surface-sunken-2)' : 'var(--surface-sunken-2)') : asks ? (lit && !sel ? CARD_ASKS.faceLit : CARD_ASKS.face) : lit && !sel ? 'var(--surface-hover-raised)' : 'var(--surface-raised)',
        border: '1px ' + (waits ? 'dashed' : 'solid') + ' ' + (sel ? CARD_SELECTED.ring : asks ? (lit ? CARD_ASKS.edgeLit : CARD_ASKS.edge) : lit ? 'var(--border-strong)' : waits ? 'var(--border-frame)' : 'var(--border-rule)'),
        boxShadow: sel ? CARD_SELECTED.shadow : 'none',
        opacity: relation === 'unrelated' || miss ? CARD_RELATION.unrelatedOpacity : 1, transition: 'opacity var(--dur-hover) var(--ease-soft), var(--transition-wash)', ...(style as CSSProperties),
      }}>
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        <span style={{ fontFamily: 'var(--font-mono)', whiteSpace: 'nowrap' }}><StatusDot state={done ? 'done' : run ? run.state : isBlocked ? 'blocked' : 'none'} /><CardNumber number={number} /></span>
        {run ? <RunChip state={run.state} label={run.label} /> : isBlocked && !done ? <BlockedStatus /> : null}
      </div>
      <div {...titleClip} style={{ fontSize: 13, lineHeight: 1.4, color: waits || done ? 'var(--text-2)' : 'var(--text-1)', overflowWrap: 'anywhere', display: '-webkit-box', WebkitBoxOrient: 'vertical', WebkitLineClamp: done ? DONE_TITLE_LINES : TITLE_LINE_MAX, overflow: 'hidden' }}>{shownTitle}</div>
      {run && run.steps ? <StepStrip steps={run.steps} active={!quiet} /> : null}
      {run && (run.line || run.startedAt) ? <div style={{ display: 'flex', alignItems: 'baseline', gap: 8, fontSize: 11.5, lineHeight: 1.4, color: 'var(--text-2)' }}><span title={typeof run.line === 'string' ? run.line : undefined} style={{ minWidth: 0, overflowWrap: 'anywhere', display: '-webkit-box', WebkitBoxOrient: 'vertical', WebkitLineClamp: RUN_LINE_MAX, overflow: 'hidden' }}>{run.line}</span>{run.startedAt && run.state === 'running' ? <span style={{ marginLeft: 'auto', flex: 'none' }}><RunClock run={run} /></span> : null}</div> : null}
      {run && reopened.length ? <ReopenedLine numbers={reopened} /> : null}
      {(priority || size || saving) && (!done || saving) ? (
        <div data-part="footer" style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap', marginTop: 1 }}>
          {priority && !done ? <CardChip tone="priority">{priority}</CardChip> : null}
          {size && !done ? <CardChip tone="size">{size}</CardChip> : null}
          {saving ? <span style={{ marginLeft: 'auto' }}><SavingLine /></span> : null}
        </div>
      ) : null}
    </div>
    </CardTint.Provider>
  )
}
