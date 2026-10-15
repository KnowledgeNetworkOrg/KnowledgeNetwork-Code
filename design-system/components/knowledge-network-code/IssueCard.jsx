import React from 'react'
import { StepStrip } from './StepStrip.jsx'
import { PillButton } from '../chrome/PillButton.jsx'
import { IconButton, useClipped } from '../chrome/IconButton.jsx'
import { MatchTitle, matchParts } from '../chrome/TextInput.jsx'
import { SavingLine } from './BoardStates.jsx'
import { LabelPaint, LabelName } from '../graph/DomainDot.jsx'

/** the status chip per run state. Running pond, needs-answer acorn (renamed from "asks you", owner 2026-10-04) (caution), failed berry,
 *  ready-to-judge moss, no runs neutral. `label` is the word the chip says when the caller gives
 *  none ("PR #239" is a ready card's usual label). */
export const RUN_CHIP = {
  running: { wash: 'var(--state-selected-wash)', ink: 'var(--pond-600)', label: 'running' },
  asks: { wash: 'var(--accent-walk-wash)', ink: 'var(--text-walk)', label: 'needs answer' },
  failed: { wash: 'var(--state-danger-wash)', ink: 'var(--state-danger)', label: 'failed' },
  ready: { wash: 'var(--accent-primary-wash)', ink: 'var(--accent-primary-ink)', label: 'ready to judge' },
  none: { wash: 'var(--surface-sunken-2)', ink: 'var(--text-2)', label: 'no runs yet' },
  /** a closed issue (owner 2026-10-04, option B3): neutral, the same at every size */
  done: { wash: 'var(--surface-sunken)', ink: 'var(--text-2)', label: 'done' },
}

/** hover AND keyboard focus, held in state: an inline style beats `[data-kn-hover]`'s :hover, so
 *  every button here keeps the system's hover recipe in state instead (tokens/base.css). */
export function useLit(disabled) {
  const [h, setH] = React.useState(false), [f, setF] = React.useState(false)
  const on = !disabled && (h || f)
  return [on, {
    onMouseEnter: () => setH(true), onMouseLeave: () => setH(false),
    onFocus: (e) => setF(!e.currentTarget.matches || e.currentTarget.matches(':focus-visible')), onBlur: () => setF(false),
  }]
}

/** THE CARD USES THE SYSTEM'S BUTTONS (owner 2026-10-04): its own drawn buttons are gone. A text
 *  action is a `PillButton`, a corner mark is an `IconButton`. These two names survive only so an
 *  import does not break; they forward and add nothing. */
const PILL_TONE = { plain: 'quiet', primary: 'primary', stop: 'danger' }
/** @deprecated use `PillButton` (quiet / primary / danger). Forwards `kind` plain → quiet,
 *  primary → primary, stop → danger. */
export function CardButton({ kind = 'plain', onClick, disabled, title, glyph, children }) {
  return <PillButton tone={PILL_TONE[kind] || 'quiet'} onClick={onClick} disabled={disabled} title={title} glyph={glyph}>{children}</PillButton>
}
/** @deprecated use `IconButton` at `size={24}`. A ✕ child becomes the drawn `CloseMark`. */
export function CardSquare({ title, onClick, children }) {
  return <IconButton size={24} title={title} onClick={onClick}>{children === '✕' ? undefined : children}</IconButton>
}

/** a text link inside a card (Change…). Lit: underlined; the colour does not change. */
export function CardLink({ onClick, children, style }) {
  const [lit, ev] = useLit(false)
  return <button type="button" onClick={onClick} {...ev} style={{ border: 0, background: 'none', padding: 0, font: '500 12px var(--font-ui)', color: 'var(--text-accent)', cursor: 'pointer', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, ...style }}>{children}</button>
}

/** the dot before a card's number: which GROUP the card is in, as a traffic light (owner
 *  2026-10-04, option F); the pill beside it says exactly what. THREE colours, not one per state:
 *  GREEN going, nothing for you (running) · AMBER your turn (needs answer, ready to judge) · RED
 *  stopped (failed, blocked). Not started is a hollow ring. Red means "cannot move", not "broken":
 *  the pill tells failed from blocked. Blue was not used because pond beside moss could not be
 *  told apart at 7px. Still, never pulsing: the strip carries motion. */
/** THE SELECTED CARD'S RING (owner 2026-10-04; INK since 2026-10-05): a neutral, not a hue. In this
 *  app pond means RUNNING (the strip, the chip, the pipeline's mark), so a pond ring around a clicked
 *  card read as "this one is running". It was bark (`--border-frame`) until 2026-10-05, when a card
 *  picked from the bell was hard to find on a busy board. Ink was tried and read as a hard grey
 *  outline (owner, same day), so the ring went back to BARK and the card is LIFTED instead: a soft
 *  halo of the lift's own brown 5px round the ring, and `--lift-2` beneath, so it stands up off the
 *  flat cards round it. Elevation, not a hue. `shadow` is the whole box-shadow; never rebuild it.
 *  2px ring (1px border plus 1px ring), 5px halo at 0.10: CHOSEN. */
export const CARD_SELECTED = { ring: 'var(--border-frame)', shadow: '0 0 0 1px var(--border-frame), 0 0 0 5px rgba(53, 49, 42, 0.10), var(--lift-2)' }

/** A CARD WHOSE RUN NEEDS YOUR ANSWER IS TINTED AMBER (owner 2026-10-09, option C of
 *  `ideas/needs-answer-attention-rig.html`): the whole face, so it is found from across the board.
 *  ONLY `run.state === 'asks'`: ready to judge and failed stay white. It lasts exactly as long as the
 *  run is in that state; nothing remembers "seen". `faceLit`/`edgeLit` are its hover and focus.
 *  Its chip turns WHITE on the tint (`chip`): the chip's own wash is acorn-50, the face's colour, and
 *  would vanish. Drawn by `IssueCard` and `GrownCard` themselves; the host passes nothing. All
 *  CHOSEN. Reverses 2026-10-04's "no coloured edge for needs you". */
export const CARD_ASKS = { face: 'var(--acorn-50)', faceLit: 'var(--acorn-100)', edge: 'var(--acorn-200)', edgeLit: 'var(--acorn-300)', chip: 'var(--surface-raised)' }
/* true inside a card drawn on CARD_ASKS' face: every chip in it whose wash is the tint's own colour
   (needs answer, priority, blocked: all acorn-50) turns white by itself, so no caller can forget one */
export const CardTint = React.createContext(false)

export const STATUS_GROUP = { running: 'go', asks: 'you', ready: 'you', failed: 'stop', blocked: 'stop', none: 'none', done: 'none' }
export const STATUS_DOT = {
  go: { fill: 'var(--accent-primary)' },
  you: { fill: 'var(--accent-walk)' },
  stop: { fill: 'var(--state-danger)' },
  none: { ring: 'var(--border-strong)' },
}

/** THE CARD'S NUMBER, or "draft" when it has none (owner 2026-10-05: a draft has no issue yet, and a
 *  bare "#" read as a fault). Set inside the number's mono run; the word itself is in the UI font,
 *  so it reads as a word, not a code. Every place that prints a card's number draws this. */
export function CardNumber({ number }) {
  if (number == null || number === '') return <span data-draft="" style={{ fontFamily: 'var(--font-ui)', fontStyle: 'italic' }}>draft</span>
  return <>#{number}</>
}

/** the status dot. 7px, set inside the number's own text run so it shares its baseline
 *  (`verticalAlign: middle` puts its centre at the x-height's middle). */
export function StatusDot({ state = 'none', title }) {
  const p = STATUS_DOT[STATUS_GROUP[state] || 'none']
  return <span role={title ? 'img' : undefined} aria-label={title} aria-hidden={title ? undefined : true} style={{ display: 'inline-block', boxSizing: 'border-box', width: 7, height: 7, borderRadius: '50%', marginRight: 5, verticalAlign: 'middle', position: 'relative', top: -1, background: p.fill || 'transparent', border: p.ring ? '1.5px solid ' + p.ring : 'none' }} />
}

/** a run that has done nothing for this long is QUIET: its sweep stops, its clock freezes, and
 *  the card says "quiet for 6m" in acorn. 3 minutes, CHOSEN: longer than an ordinary pause
 *  between tool calls, short enough that a hung run is noticed while it still matters. */
export const QUIET_AFTER_MS = 180000

function useNow(on) {
  const [now, setNow] = React.useState(() => Date.now())
  React.useEffect(() => {
    if (!on) return
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(t)
  }, [on])
  return now
}
function clock(ms) {
  const s = Math.max(0, Math.floor(ms / 1000)), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), ss = s % 60
  const two = (n) => String(n).padStart(2, '0')
  return h ? h + ':' + two(m) + ':' + two(ss) : m + ':' + two(ss)
}
/** is this running run quiet at `now`? Lower-case: used by `RunClock`, `IssueCard`, `GrownCard`. */
export function runIsQuiet(run, now) {
  return !!(run && run.state === 'running' && run.lastActivityAt && now - run.lastActivityAt >= (run.quietAfterMs || QUIET_AFTER_MS))
}

/**
 * THE RUN'S TICKING CLOCK — elapsed time since `startedAt`, counting each second (m:ss under an
 * hour, h:mm:ss over), in tabular figures so it does not jitter. When the run goes quiet it
 * stops counting and says "quiet for 6m" in acorn instead. A changing number is not motion, so it
 * keeps counting under reduced motion.
 */
export function RunClock({ run }) {
  const live = !!(run && run.state === 'running' && run.startedAt)
  const now = useNow(live)
  if (!live) return null
  if (runIsQuiet(run, now)) return <span style={{ color: 'var(--text-walk)', fontWeight: 600, whiteSpace: 'nowrap' }}>quiet for {Math.floor((now - run.lastActivityAt) / 60000)}m</span>
  return <span style={{ fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap' }}>{clock(now - run.startedAt)}</span>
}

/** what a card looks like while ANOTHER card is selected. `unrelated` fades to 0.22 — CHOSEN
 *  lower than `--opacity-disabled` (0.35) so a greyed blocked card (solid, dashed edge) can never
 *  read as a faded one. */
export const CARD_RELATION = { unrelatedOpacity: 0.22 }

/** a stop sign and its words, the one mark a blocked card wears (owner 2026-10-04: the padlock read
 *  as a printer at 9px). The octagon is drawn to the padlock's exact ink box, so the alignment
 *  measured for it still holds: it stands ON THE TEXT'S BASELINE and reaches its ascenders
 *  (measured off the render at 8×, 2026-10-04) — 9px, baseline-aligned, its drawing shifted 0.6
 *  units down inside the viewBox so the ink, not the box, sits on the line. */
export function BlockedMark({ children = 'blocked' }) {
  return (
    <span style={{ display: 'inline-flex', alignItems: 'baseline', gap: 4, fontSize: 11, lineHeight: 1, fontWeight: 500, color: 'var(--text-2)', whiteSpace: 'nowrap' }}>
      <svg width="9" height="9" viewBox="0 -0.6 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" aria-hidden="true" style={{ display: 'block', flex: 'none' }}><polygon points="4.2,1.8 7.8,1.8 10.4,4.4 10.4,8 7.8,10.6 4.2,10.6 1.6,8 1.6,4.4" strokeLinejoin="round" /><path d="M4.2 6.2h3.6" strokeLinecap="round" /></svg>
      {children}
    </span>
  )
}

export function RunChip({ state = 'none', label }) {
  const p = RUN_CHIP[state] || RUN_CHIP.none
  const onTint = React.useContext(CardTint) && p.wash === 'var(--accent-walk-wash)'
  return <span style={{ fontSize: 11, fontWeight: 500, padding: '1px 6px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: onTint ? CARD_ASKS.chip : p.wash, color: p.ink }}>{label || p.label}</span>
}

/** the run's line on a board card stops at this many lines and ends in …; the whole line is its
 *  tooltip and is in the grown card. 2, CHOSEN: room for a failure's reason, not its path. */
export const RUN_LINE_MAX = 2

/** a board card's TITLE stops at this many lines and ends in …; hovering a cut title shows it whole
 *  (`useClipped`, measured, never by length), and the grown card shows it in full. 3, CHOSEN
 *  (owner 2026-10-04): most titles fit in two at 250px, so three cuts only the long ones. */
export const TITLE_LINE_MAX = 3

/** THE APP'S RUN, AS THE CARD DRAWS IT (2026-10-04). Knowledge Network Code's `Run` (api/runs.ts)
 *  has seven states and seven step states; the card has five and five. The mapping is CODE here so
 *  the face, the grown card and the popup cannot map it three ways. Reads only fields of the app's
 *  shape: `state`, `pullRequestNumber`, `currentPosition`, `steps[].state`, `steps[].performer`.
 *  Returns null for no run to draw (no run, or only Cancelled ones: pass the newest non-Cancelled). */
export function CardStepState(runState, step) {
  const s = step && step.state
  const ended = runState === 'Failed' || runState === 'Interrupted' || runState === 'Cancelled'
  if (s === 'Succeeded') return 'done'
  if (s === 'FixRequested') return 'fix'
  if (s === 'Running') return step.performer === 'Person' ? 'asks' : 'running'
  if (s === 'Failed') return 'failed'
  if (s === 'Interrupted' || s === 'Cancelled') return 'cancelled'
  if (s === 'Waiting' && ended) return 'skipped'
  return 'next'
}
export function CardRunState(run) {
  if (!run || run.state === 'Cancelled') return null
  const steps = run.steps || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  if (run.state === 'Failed' || run.state === 'Interrupted') return 'failed'
  if (cur && cur.performer === 'Person' && (run.state === 'Idle' || cur.state === 'Running')) return 'asks'
  if (run.state === 'Finished') return 'ready'
  return 'running'
}

/** WHICH RUN A CARD DRAWS (2026-10-05, so the app writes this once, not in three places): of the
 *  app's runs (`fetchRuns()`), the newest by `startedAt` that belongs to this card and is not
 *  Cancelled, or null. A run belongs to a card by `repository` and `cardNumber` together, the
 *  app's own rule (`runsFor` in BoardPage.tsx: a run is against a repository, a card is a view of
 *  an issue), so a draft (no number) never has one, and neither does a card with no `repository`
 *  (2026-10-07, KC-015's review: `runsFor` gives such a card `[]`; this matched every repository).
 *  The same as the app's `shownRun(runsFor(...))`.
 *  The face, the grown card, the bell and the filter row all read the run this returns. */
export function CardRunOf(card, runs) {
  if (!card || card.number == null || card.repository == null || !runs || !runs.length) return null
  let best = null, bestAt = -Infinity
  for (const r of runs) {
    if (!r || r.state === 'Cancelled' || r.cardNumber !== card.number) continue
    if (r.repository !== card.repository) continue
    const at = new Date(r.startedAt).getTime() || 0
    if (!best || at > bestAt) { best = r; bestAt = at }
  }
  return best
}

/** WHO THE ISSUE IS ASSIGNED TO (owner 2026-10-05, superseding "no assignees anywhere": the board
 *  filters by assignee, so the card must say whose it is). Drawn ONLY where the card is expanded: the
 *  grown card, in its top row beside ✕, and the popup's side column. Never on the board face.
 *  NO TEXT (owner 2026-10-05): one GitHub avatar per assignee, 20px circles in a row, each with the
 *  login as its tooltip and alt text; the row says "assigned to …" to assistive tech. An avatar that
 *  fails to load shows the person mark in its circle instead of a letter. Nothing when nobody is. */
export const ASSIGNEE_AVATAR = 20
export function AssigneeAvatarUrl(login) { return 'https://github.com/' + encodeURIComponent(login) + '.png?size=' + ASSIGNEE_AVATAR * 2 }
function Avatar({ login, src }) {
  const [broken, setBroken] = React.useState(false)
  const n = ASSIGNEE_AVATAR
  return (
    <span title={login} style={{ userSelect: 'none', WebkitUserSelect: 'none', width: n, height: n, flex: 'none', boxSizing: 'border-box', borderRadius: '50%', overflow: 'hidden', border: '1px solid var(--border-hair)', background: 'var(--surface-sunken-2)', color: 'var(--text-3)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      {broken ? <PersonMark size={11} /> : <img src={src || AssigneeAvatarUrl(login)} alt={login} width={n} height={n} onError={() => setBroken(true)} draggable={false} style={{ display: 'block', width: '100%', height: '100%', objectFit: 'cover' }} />}
    </span>
  )
}
/** 3 — the most avatars `GrownCard`'s top row draws before "+N" (owner 2026-10-10, after KC-019's
 *  report that 4+ pushed minimize out of the card). CHOSEN: three plus the count leave the run chip
 *  its room on the narrowest column */
export const ASSIGNEE_MAX = 3
export function CardAssignees({ names = [], avatars, max }) {
  if (!names || !names.length) return null
  const over = max > 0 && names.length > max ? names.slice(max) : []
  const shown = over.length ? names.slice(0, max) : names
  return <div data-assignees="" role="group" aria-label={'assigned to ' + names.join(', ')} style={{ display: 'flex', flexWrap: over.length ? 'nowrap' : 'wrap', gap: 4, alignItems: 'center' }}>{shown.map((l) => <Avatar key={l} login={l} src={avatars && avatars[l]} />)}{over.length ? <span data-assignees-more="" title={over.join(', ')} aria-hidden="true" style={{ userSelect: 'none', WebkitUserSelect: 'none', flex: 'none', boxSizing: 'border-box', height: ASSIGNEE_AVATAR, minWidth: ASSIGNEE_AVATAR, padding: '0 5px', borderRadius: ASSIGNEE_AVATAR / 2, border: '1px solid var(--border-hair)', background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontSize: 11, fontWeight: 500, display: 'flex', alignItems: 'center', justifyContent: 'center', fontVariantNumeric: 'tabular-nums' }}>+{over.length}</span> : null}</div>
}

/** the person mark, drawn: a head and a shoulders arc. 12px, 1.4 stroke, `currentColor`. */
export function PersonMark({ size = 12 }) {
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" style={{ display: 'block' }}><circle cx="6" cy="4" r="2.2" /><path d="M1.8 10.8a4.2 4.2 0 0 1 8.4 0" /></svg>
}

/** A BLOCKER REOPENED WHILE THIS CARD RAN (owner 2026-10-04). "Blocked" shows only when a card has
 *  no run, so a card whose blocker came back mid-run said nothing. One line in acorn (caution in
 *  this app): "#77 reopened while this ran." The run is NOT stopped; whether its work still holds
 *  is the reader's call. Board card and grown card both draw it. */
export function ReopenedLine({ numbers = [] }) {
  if (!numbers.length) return null
  const list = numbers.map((n) => '#' + n)
  const words = list.length === 1 ? list[0] : list.slice(0, -1).join(', ') + ' and ' + list[list.length - 1]
  return <div role="status" style={{ display: 'flex', alignItems: 'baseline', gap: 6, fontSize: 11.5, lineHeight: 1.4, color: 'var(--text-walk)', overflowWrap: 'anywhere' }}><span aria-hidden="true" style={{ flex: 'none', width: 6, height: 6, borderRadius: '50%', background: 'var(--accent-walk)', position: 'relative', top: -1 }} />{words} reopened while this ran.</div>
}

/** A DONE CARD IS QUIETER AND, ON THE BOARD, COMPACT (owner 2026-10-04, option B3 of
 *  `ideas/card-state-wash-rig.html`). Its text takes the softer ink (`--text-2`, which passes 4.5:1
 *  on the white card; `--text-3` did not) at ALL THREE SIZES, so opening it never changes its
 *  colours. On the board only it shrinks to its dot, number and a `DONE_TITLE_LINES`-line title, no
 *  chips, no strip: the Done column is the longest and the least read. No tint: green is "going". */
export const DONE_TITLE_LINES = 1

/** WHEN A FILTER MATCHES NOTHING (owner 2026-10-04): one line above the board, saying so in words,
 *  with a way out. Under option B every card has faded, and without this the board just looks
 *  broken. The host places it (above the columns, under its filter box) and shows it only when the
 *  filter is on and no card matches. */
export function NoMatchNote({ query, onClear }) {
  return (
    <div role="status" style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap', padding: '10px 14px', border: '1px solid var(--border-rule)', borderRadius: 12, background: 'var(--surface-raised)', fontFamily: 'var(--font-ui)', fontSize: 13.5, color: 'var(--text-1)' }}>
      <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>No cards match <b style={{ fontWeight: 600 }}>“{query}”</b>.</span>
      <span style={{ fontSize: 12.5, color: 'var(--text-2)', marginRight: 'auto' }}>The filter looks in titles and labels.</span>
      <PillButton size="sm" onClick={onClear}>clear filter</PillButton>
    </div>
  )
}

/** what a running card's line says each step is doing, after the agent's name: "claude: implementing"
 *  (owner 2026-10-04). Steps not listed show their own name. */
export const STEP_VERB = { plan: 'planning', 'plan-review': 'reviewing the plan', implementation: 'implementing', review: 'reviewing', check: 'checking', delivery: 'opening the pull request' }

/** the word a size chip says for GitHub's Size value. Anything not listed is shown as given. */
export const SIZE_WORD = { XS: 'extra small', S: 'small', M: 'medium', L: 'large', XL: 'extra large' }

export function CardChip({ tone = 'plain', quiet = false, children }) {
  // a host (or an editor) may wrap the letter in one element; read through a single text child
  const raw = typeof children === 'string' ? children : children && children.props && typeof children.props.children === 'string' ? children.props.children : null
  if (tone === 'size' && raw && SIZE_WORD[raw.trim().toUpperCase()]) children = SIZE_WORD[raw.trim().toUpperCase()]
  const t = tone === 'priority' ? ['var(--accent-walk-wash)', 'var(--text-walk)'] : tone === 'size' ? ['var(--state-selected-wash)', 'var(--text-2)'] : tone === 'blocked' ? ['var(--accent-walk-wash)', 'var(--text-walk)'] : ['var(--surface-sunken-2)', 'var(--text-2)']
  if (quiet) { t[0] = 'var(--surface-sunken)'; t[1] = 'var(--text-2)' }
  if (React.useContext(CardTint) && t[0] === 'var(--accent-walk-wash)') t[0] = CARD_ASKS.chip
  /* a chip is a tag, not text: a drag across the card skips it (owner 2026-10-05) */
  return <span style={{ fontSize: 11, fontWeight: 500, padding: '1px 5px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: t[0], color: t[1] }}>{children}</span>
}

/** A GITHUB LABEL AS A CHIP, IN ITS OWN COLOUR (owner 2026-10-12). Pass `label` as GitHub has it,
 *  `{ name, color }`, or a bare name. The hue is the GitHub colour snapped to the ring; a grey stays
 *  neutral; a name with no colour gets a hue from the name (`LabelPaint`). Light wash, ink in the
 *  hue: a label is a tag, and must not out-shout the run chip or ▶ run. `quiet` draws it neutral;
 *  NOTHING IN THE SYSTEM PASSES IT (owner 2026-10-15: a done card keeps its labels in colour, as the
 *  popup always did). Kept for a caller that has a reason. Same box as `CardChip`. */
/** a label chip's side padding, 5, CHOSEN. Exported so a row of chips under text can hang left by
 *  it and put the chip's TEXT on the text's edge (`CardWhere`, owner 2026-10-15) */
export const LABEL_CHIP_PAD = 5
export function LabelChip({ label, quiet = false }) {
  const name = LabelName(label)
  if (!name) return null
  const p = quiet ? { wash: 'var(--surface-sunken)', ink: 'var(--text-2)' } : LabelPaint(label)
  return <span data-label-hue={quiet ? undefined : p.hue || undefined} style={{ fontSize: 11, fontWeight: 500, padding: '1px ' + LABEL_CHIP_PAD + 'px', borderRadius: 5, whiteSpace: 'nowrap', userSelect: 'none', WebkitUserSelect: 'none', background: p.wash, color: p.ink }}>{name}</span>
}

/** the blocked STATUS: a stop sign and "blocked" in an OUTLINED chip, in the status slot where a run's
 *  chip would sit. Outlined, not filled, CHOSEN (owner 2026-10-04): a filled chip read too loud for
 *  a state that asks nothing of you, and a hairline shows on a white card and a greyed one alike.
 *  No count — which cards, and how many, is the grown card's job. */
function BlockedStatus() {
  return <span style={{ display: 'inline-flex', alignItems: 'center', boxSizing: 'border-box', height: 18, padding: '1px 6px 0', borderRadius: 5, border: '1px solid var(--border-rule)', userSelect: 'none', WebkitUserSelect: 'none' }}><BlockedMark /></span>
}

/**
 * A CARD ON THE BOARD — the balanced face (C2, owner 2026-10-03): number and status on top
 * (the run's chip, or "blocked" with a stop sign), the title, the run's strip and line if it has one, and priority and size as the FOOTER
 * (owner 2026-10-04); a card with a run adds its
 * `StepStrip` and one line saying where it is or why it stopped. Everything else is one click
 * away (`GrownCard`, then `CardPopup`).
 *
 * WHILE ANOTHER CARD IS SELECTED, `relation` says how this one stands to it, with NO words
 * (owner 2026-10-04: "blocks #78" / "waits on #78" lines were confusing; the host's arrows carry
 * the direction): `waits` greys the card (sunken face, dashed edge, muted title, the blocked
 * pill), because a card that waits is blocked; `blocks` stays as it is; a blocker that is DONE is
 * just `unrelated`; `unrelated` fades it. `selected` draws the bark
 * ring with a halo and a lift (`CARD_SELECTED`; pond would say running). The arrows between cards are the host's to draw; this component only states the relation.
 *
 * A card with `onClick` LIGHTS on hover and keyboard focus (owner 2026-10-04): its face steps one
 * shade (`--surface-hover-raised`) and its edge to `--border-strong`; nothing moves. A greyed
 * waiting card lights too (owner 2026-10-04: it opens to its details like any card): the
 * `--surface-hover` wash laid over its sunken face, and its dashed edge darkens. The selected card
 * keeps its ring.
 */
/** WHILE A FILTER IS ON (owner 2026-10-04, option B of `ideas/board-filter-match-rig.html`): a
 *  card that matches keeps full strength and its title's matching words take the system's filter
 *  highlighter (`MatchTitle`, the same mark every filtered list uses); a card that does not match
 *  fades to `CARD_RELATION.unrelatedOpacity`, the selection's fade. No ring: every hue on this
 *  board already has a meaning. `hit` defaults to "the title contains the query"; pass it when the
 *  host matches on more than the title (labels, body). Capitalised, so it reaches the namespace. */
export function CardFilterHit(title, filter) {
  if (!filter) return true
  if (typeof filter.hit === 'boolean') return filter.hit
  return !filter.query || (typeof title === 'string' && !!matchParts(title, filter.query))
}

/* A DOUBLE-CLICK OPENS THE CARD IT BEGAN ON (owner 2026-10-09). The first click grows or shrinks a
   card, and the cards round it move, so the second click can land on a DIFFERENT card: that one is
   ignored. The record is shared by `IssueCard` and `GrownCard`, because one card's face and its grown
   card are different elements: the second click of a double-click usually lands on the other one.
   Clicks past the second (a triple click) do nothing. No timer: the first click acts at once.
   EVERY first click anywhere clears the record first (a capture listener on window, which runs
   before React's), so only a first click that landed on a card can arm it: double-clicking
   minimize, stop run or the board's background never opens the card that moved under the pointer.
   THE RECORD IS THE REPOSITORY AND THE NUMBER TOGETHER (owner 2026-10-12, from KC-020's closing
   comment): one board can show several repositories, and two of them can each have a #12. The same
   pair `CardRunOf` and `NeedsYouItems` key by. A draft (no number) is keyed by its title, marked as a
   draft so a draft titled "#12" never matches card #12. */
export function cardKey(repository, number, title) { return number != null ? (repository || '') + '#' + number : typeof title === 'string' ? 'draft:' + title : title }
let lastCardClick = null
if (typeof window !== 'undefined') window.addEventListener('click', (e) => { if (e.detail === 1) lastCardClick = null }, true)
export function cardClick(e, key, single, open) {
  if (e.detail >= 2) {
    if (e.detail === 2 && open && lastCardClick === key) { lastCardClick = null; const s = window.getSelection && window.getSelection(); if (s) s.removeAllRanges(); open(e) }
    return
  }
  lastCardClick = key
  if (single) single(e)
}
/* the second press of a double-click selects no word: the card opens instead */
export function cardPressNoWord(e) { if (e.detail >= 2) e.preventDefault() }

export function IssueCard({ number, repository, title, priority, size, run, blocked = false, relation = 'none', filter, saving = false, done = false, reopened = [], tabIndex, onClick, onOpen, style }) {
  if (done) run = null
  const miss = !CardFilterHit(title, filter)
  const titleClip = useClipped(typeof title === 'string' ? title : null)
  const shownTitle = filter && filter.query && typeof title === 'string' && !miss ? <MatchTitle text={title} match={filter.query} /> : title
  const waits = relation === 'waits'
  const isBlocked = !run && (blocked || waits)
  const [lit, litEv] = useLit(!onClick)
  const sel = relation === 'selected'
  const asks = !!(run && run.state === 'asks') && !waits
  const now = useNow(!!(run && run.state === 'running' && run.lastActivityAt))
  const quiet = runIsQuiet(run, now)
  /* a click that ENDS a text selection inside the card does not open it (owner 2026-10-05: the
     card's text can be selected and copied). Keys still open it. */
  const click = onClick || onOpen ? (e) => { const s = typeof window !== 'undefined' && window.getSelection && window.getSelection(); if (e.detail < 2 && s && !s.isCollapsed && e.currentTarget.contains(s.anchorNode)) return; cardClick(e, cardKey(repository, number, title), onClick, onOpen) } : undefined
  return (
    <CardTint.Provider value={asks}>
    <div role={onClick ? 'button' : undefined} tabIndex={onClick ? (tabIndex == null ? 0 : tabIndex) : undefined} onClick={click} onMouseDown={onOpen ? cardPressNoWord : undefined}
      onKeyDown={onClick ? (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onClick(e) } } : undefined}
      {...(onClick ? litEv : null)} data-lit={lit ? '' : undefined}
      data-board-card="" data-relation={relation} style={{
        boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 7, padding: '10px 11px', borderRadius: 12,
        fontFamily: 'var(--font-ui)', cursor: onClick ? 'pointer' : 'default',
        background: waits ? (lit ? 'linear-gradient(var(--surface-hover), var(--surface-hover)) var(--surface-sunken-2)' : 'var(--surface-sunken-2)') : asks ? (lit && !sel ? CARD_ASKS.faceLit : CARD_ASKS.face) : lit && !sel ? 'var(--surface-hover-raised)' : 'var(--surface-raised)',
        border: '1px ' + (waits ? 'dashed' : 'solid') + ' ' + (sel ? CARD_SELECTED.ring : asks ? (lit ? CARD_ASKS.edgeLit : CARD_ASKS.edge) : lit ? 'var(--border-strong)' : waits ? 'var(--border-frame)' : 'var(--border-rule)'),
        boxShadow: sel ? CARD_SELECTED.shadow : 'none',
        opacity: relation === 'unrelated' || miss ? CARD_RELATION.unrelatedOpacity : 1, transition: 'opacity var(--dur-hover) var(--ease-soft), var(--transition-wash)', ...style,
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
