import { useState } from 'react'
import type { CSSProperties, MouseEvent, ReactNode } from 'react'
import { MinimizeMark } from './VersionedGroup'
import { Pipeline } from './Pipeline'
import type { PipelineStep } from './Pipeline'
import { RunChip, CardChip, LabelChip, BlockedMark, RunClock, runIsQuiet, StatusDot, CardLink, CARD_SELECTED, CARD_ASKS, CardTint, ReopenedLine, CardNumber, CardAssignees, ASSIGNEE_MAX, cardClick, cardKey, cardPressNoWord } from './IssueCard'
import type { IssueCardRun } from './IssueCard'
import { LabelName } from './labelPaint'
import type { IssueLabel } from './labelPaint'
import { PillButton } from './PillButton'
import { IconButton } from './IconButton'
import { useNow } from './useNow'

export interface GrownCardLink {
  number: number
  title: ReactNode
  /** the blocker's column, shown at the right ("Backlog") */
  where?: string
  /** `done` is struck through and does not lock Run; `review` is drawn acorn */
  state?: 'open' | 'review' | 'done'
}
export interface GrownCardProps {
  /** the issue's number. A draft has none: pass nothing or null, never 0 or '', and the card says "draft" */
  number?: number | null
  title: ReactNode
  priority?: string
  size?: string
  /** pass GitHub's `{ name, color }`: a bare name still draws, but its hue then comes from the name and the repo owner's colour is lost */
  labels?: IssueLabel[]
  /** the issue's assignees, GitHub logins: a row of avatars in the top row, before minimize, no text, capped at `ASSIGNEE_MAX` with a "+N" pill; empty draws nothing. Pass the whole list, never a trimmed one */
  assignees?: string[]
  /** one or two sentences: what the card is about */
  summary?: ReactNode
  /** a run in progress or finished. Its body wins over the other two */
  run?: IssueCardRun & { steps: PipelineStep[]; now?: { title: ReactNode; lines?: ReactNode[] } }
  /** every blocker, done ones included: the card decides from it whether Run is locked, so there is no separate "blocked" flag */
  waitsOn?: GrownCardLink[]
  /** the cards waiting on this one, listed under "blocks" in every body; with none, nothing is said */
  blocks?: GrownCardLink[]
  /** who a new run would use */
  startWith?: { agent: string; reviewer: string }
  /** the issue's URL: draws a link at the foot's left, "GitHub ↗", beside the foot's pills. Pass it on every card that has an issue; a draft has none */
  issueUrl?: string
  /** the repository's label, passed ONLY when the board spans more than one: take it from `RepoLabels(everyRepoOnTheBoard)[thisRepo]`, the name alone ("KnowledgeNetwork-Code") or "owner/name" only where two names clash. Never build it yourself. The link reads it instead of "GitHub". A done card whose `done.prUrl` equals `issueUrl` draws no foot link: the done body links that page. On one line, cut with … when too long, so never wrap or shorten it yourself */
  repository?: string
  /** opens the popup: the quiet "open" pill in the foot's right corner, after the foot's other pills, on
   *  every body, and a double-click on the card. Must leave this card grown */
  onOpen?: () => void
  /** minimize, the line at the top right, and a click on the card itself: back to the `IssueCard` face */
  onShrink?: () => void
  onRun?: () => void
  onCancel?: () => void
  /** the cancel is disabled while the run's cancel is still finishing in the background */
  cancelDisabled?: boolean
  /** a paused run's way back to its decision: drawn beside cancel run, only on a run that is paused */
  onResume?: () => void
  /** merge the run's pull request: a primary pill in the foot, before open, only on a ready run.
   *  Return the merge's promise and the pill is disabled and reads "merging…" until it settles */
  onMerge?: () => void | Promise<unknown>
  onChange?: () => void
  style?: Record<string, string | number>
  /** the issue is CLOSED on GitHub, never a column name: softer ink, quiet priority and size chips, labels still in their colours, a grey "done" chip and the hollow dot; in place of the run body one line and a link to the pull request, and no buttons but open. `run` and `waitsOn` are ignored. The line says only what the chip cannot: a merged PR draws "Merged as PR #231." and the link, `not_planned` draws `label: 'not planned'` and no line, and a plain close passes `done={{}}` and draws no line, since the chip already says it is closed. Never word the close date into the line: it would repeat on every card */
  done?: { line?: ReactNode; label?: string; prUrl?: string; prLabel?: string; /** what the card cost to finish, all runs; its own line under `line` */ total?: ReactNode }
  /** blockers that reopened while this card ran: the acorn line under the run's "now", above Cancel. The run is not cancelled */
  reopened?: number[]
}

const LABEL: CSSProperties = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }

/** One linked card in a list: a plain row with no box of its own, because a border per row read as clutter past one row. `LinkList` gives the rows one shared well. */
function Link({ number, title, where, state }: GrownCardLink) {
  const done = state === 'done'
  return (
    <div style={{ display: 'grid', gridTemplateColumns: 'auto minmax(0,1fr) auto', gap: 6, alignItems: 'baseline', fontSize: 12, padding: '3px 0' }}>
      <span style={{ fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-3)' }}>#{number}</span>
      <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', textDecoration: done ? 'line-through' : 'none', color: done ? 'var(--text-3)' : 'var(--text-1)' }}>{title}</span>
      {where || done ? <span style={{ fontSize: 11, whiteSpace: 'nowrap', color: done ? 'var(--accent-primary-ink)' : state === 'review' ? 'var(--text-walk)' : 'var(--text-3)' }}>{done ? 'done ✓' : where}</span> : null}
    </div>
  )
}
function LinkList({ name, items }: { name: string; items: GrownCardLink[] }) {
  return <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}><span style={LABEL}>{name}</span><div style={{ display: 'flex', flexDirection: 'column', padding: '4px 9px', borderRadius: 9, background: 'var(--surface-sunken)' }}>{items.map((w) => <Link key={w.number} {...w} />)}</div></div>
}

/** The foot link's labels on a board of several repositories: pass every repository on the board
 *  as "owner/name"; returns { "owner/name": label }, the name alone, or "owner/name" where two names
 *  clash ("alice/foo", "bob/foo"). One repository, or none, returns {}: then pass no `repository`. */
export function RepoLabels(fullNames: string[]): Record<string, string> {
  const all = Array.from(new Set(fullNames))
  if (all.length < 2) return {}
  const short = (full: string) => full.slice(full.indexOf('/') + 1)
  const seen: Record<string, number> = {}
  all.forEach((full) => { seen[short(full)] = (seen[short(full)] || 0) + 1 })
  return Object.fromEntries(all.map((full) => [full, seen[short(full)] > 1 ? full : short(full)]))
}

/** Where the issue lives: a link at the foot's left, "GitHub ↗" or the repository's name. One line,
 *  never wrapping, so a long name cannot crowd the card: a name too long for the space is cut with
 *  "…" before the ↗, the full name is its tooltip, and the button beside it never shrinks.
 *  Underlined when lit. */
export function CardGitHubLink({ href, repository }: { href: string; repository?: string }) {
  const [lit, setLit] = useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" title={(repository ? repository + ': ' : '') + 'open the issue on GitHub, in a new tab'} onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} draggable={false} style={{ userSelect: 'none', WebkitUserSelect: 'none', minWidth: 0, display: 'flex', fontSize: 12, fontWeight: 500, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, whiteSpace: 'nowrap' }}><span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{repository || 'GitHub'}</span>&nbsp;↗</a>
}

/** The foot row: the GitHub link at the left, the card's buttons at the right, `open` last, so it
 *  sits in the bottom right corner. Drawn only if anything is in it. */
function Foot({ link, open, children }: { link?: ReactNode; open?: ReactNode; children?: ReactNode }) {
  const right = !!(children || open)
  if (!link && !right) return null
  return <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>{link}{right ? <span style={{ marginLeft: 'auto', flex: 'none', display: 'flex', gap: 6 }}>{children}{open}</span> : null}</div>
}

/* what a click on the grown card may land on without shrinking it: its buttons, links and fields */
const GROWN_INERT = 'button, a, input, select, textarea, label, summary, [role="button"], [role="tab"], [tabindex]'
function onControl(e: MouseEvent<HTMLDivElement>) {
  const el = e.target as HTMLElement | null
  const hit = el && el.closest ? el.closest(GROWN_INERT) : null
  return !!hit && e.currentTarget.contains(hit)
}

/**
 * A card, clicked: it grows where it sits, taller and never wider, so the columns never move. It
 * shows one of three bodies, by what the card is doing:
 *
 * - a run (`run`): a mini `Pipeline` and what the current step is doing now, with Cancel, Resume
 *   while it is paused, and Merge once it is ready with a pull request;
 * - blocked (`waitsOn` has an open item): what it waits on and what it blocks, and Run locked
 *   with its reason. A done blocker is struck through and does not count;
 * - neither: who will run it (`startWith`), Change… and ▶ Run. This and the popup's footer are
 *   the only two places a run starts.
 *
 * Done (`done`) means the issue is closed on GitHub; the `done` prop says what it draws. Its labels
 * keep their own colours: the grey "done" chip and the softer title already say it is finished,
 * and the labels still say what it was about. No buttons but open: nothing on a closed card runs.
 *
 * Minimize stays alone at the top right (one line, `MinimizeMark`, calls `onShrink`); open is a
 * quiet "open" pill in the foot's right corner, after cancel run, resume, merge or ▶ run, on every
 * body, done included. There is no ✕. Done keeps the same ink as its board face, so opening it
 * never changes its colours. The bark ring, halo and lift (`CARD_SELECTED`) say it is raised, never
 * pond: pond means running in this app.
 *
 * A click on the card itself shrinks it; a double-click opens it, here or on the face. A click
 * anywhere that is not a button, link or field (`GROWN_INERT`) calls `onShrink`, as minimize does;
 * a click that ends a text selection does not. The host's `onOpen` runs once, for this card only,
 * and must leave the card GROWN (`cardClick` in IssueCard.tsx).
 *
 * Where it lives: `issueUrl` draws a link at the foot's left, beside the foot's pills, "GitHub ↗"
 * or the repository's name when `repository` is passed. On a blocked or done card its only
 * neighbour is the open pill at the right. `assignees` draw as avatars in the top row, before minimize;
 * nothing when nobody is. At most three, then "+N" with the rest in its tooltip (`ASSIGNEE_MAX`).
 *
 * No handler, no button: minimize, open, cancel run, resume, merge, ▶ run and Change… are drawn
 * only when their handler is passed, since a button that does nothing is a fault. The blocked
 * body's locked ▶ run is the one exception: it is drawn disabled on purpose, with its reason.
 */
export function GrownCard({ number, title, priority, size, labels = [], assignees = [], summary, run: runProp, waitsOn = [], blocks = [], startWith, done, reopened = [], issueUrl, repository, onOpen, onShrink, onRun, onCancel, cancelDisabled = false, onResume, onMerge, onChange, style }: GrownCardProps) {
  const run = done ? undefined : runProp
  const open = waitsOn.filter((w) => w.state !== 'done')
  const blocked = !done && open.length > 0
  const asks = !!(run && run.state === 'asks')
  const inReview = open.filter((w) => w.state === 'review').length
  const now = useNow(!!run?.lastActivityAt)
  const quiet = runIsQuiet(run, now)
  // A merge in flight: a second press must not ask the same question twice.
  const [merging, setMerging] = useState(false)
  const merge = onMerge ? () => {
    if (merging) return
    const pending: unknown = onMerge()
    if (pending && typeof (pending as Promise<unknown>).then === 'function') {
      setMerging(true)
      void (pending as Promise<unknown>).then(() => setMerging(false), () => setMerging(false))
    }
  } : null
  // A card that is its merged pull request: the done body's link already goes there.
  const gh = issueUrl && !(done && done.prUrl === issueUrl) ? <CardGitHubLink href={issueUrl} repository={repository} /> : null
  // Minimize touches (gap 0): its 24px box already carries air round its glyph, and the avatars keep 6px before it.
  const who = assignees.length ? <CardAssignees names={assignees} max={ASSIGNEE_MAX} /> : null
  const openPill = onOpen ? <PillButton onClick={onOpen} title="open the card">open</PillButton> : null
  const click = onShrink || onOpen ? (e: MouseEvent<HTMLDivElement>) => {
    if (onControl(e)) return
    const s = typeof window !== 'undefined' && window.getSelection && window.getSelection()
    if (e.detail < 2 && s && !s.isCollapsed && e.currentTarget.contains(s.anchorNode)) return
    cardClick(e, cardKey(repository, number, title), onShrink, onOpen)
  } : undefined
  return (
    <CardTint.Provider value={asks}>
    <div data-grown="" onClick={click} onMouseDown={onOpen ? (e) => { if (!onControl(e)) cardPressNoWord(e) } : undefined} style={{
      boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: 12, borderRadius: 12, fontFamily: 'var(--font-ui)',
      // a run's body wins over the blocked body below, so its amber face wins over the blocked grey too
      background: asks ? CARD_ASKS.face : blocked ? 'var(--surface-sunken-2)' : 'var(--surface-raised)', border: '1px solid ' + CARD_SELECTED.ring,
      boxShadow: CARD_SELECTED.shadow, ...(style as CSSProperties),
    }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        {/* The top row gives way on the left: the avatars and minimize never wrap, and when
            the row is short the run chip wraps under the number. */}
        <span data-top-left="" style={{ display: 'flex', alignItems: 'baseline', gap: 7, minWidth: 0, flexWrap: 'wrap' }}><span style={{ fontFamily: 'var(--font-mono)', whiteSpace: 'nowrap' }}><StatusDot state={done ? 'done' : run ? run.state : blocked ? 'blocked' : 'none'} /><CardNumber number={number} /></span>
        {done ? <RunChip state="done" label={done.label} /> : run ? <RunChip state={run.state} label={run.label} /> : blocked ? <BlockedMark>{inReview ? inReview + ' of ' + open.length + ' in review' : 'blocked'}</BlockedMark> : <RunChip state="none" />}</span>
        {who || onShrink ? <span data-top-right="" style={{ marginLeft: 'auto', flex: 'none', display: 'flex', alignItems: 'center', gap: 0, alignSelf: 'center' }}>{who ? <span style={{ marginRight: onShrink ? 6 : 0 }}>{who}</span> : null}{onShrink ? <IconButton size={24} title="minimize to the card face" onClick={onShrink}><MinimizeMark /></IconButton> : null}</span> : null}
      </div>
      <div style={{ fontSize: 14, fontWeight: 500, lineHeight: 1.4, color: blocked || done ? 'var(--text-2)' : 'var(--text-1)', overflowWrap: 'anywhere' }}>{title}</div>
      <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
        {priority ? <CardChip tone="priority" quiet={!!done}>{priority}</CardChip> : null}{size ? <CardChip tone="size" quiet={!!done}>{size}</CardChip> : null}{labels.map((l) => <LabelChip key={LabelName(l)} label={l} />)}
      </div>
      {summary && !blocked ? <div style={{ fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>{summary}</div> : null}
      {!blocked && blocks.length ? <LinkList name="blocks" items={blocks} /> : null}
      {done && (done.line || done.total || done.prUrl) ? (
        <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, flexWrap: 'wrap', fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>
          {done.line || done.total ? <span data-done-line="" style={{ minWidth: 0, overflowWrap: 'anywhere' }}>{done.line}{done.line && done.total ? <br /> : null}{done.total}</span> : null}
          {done.prUrl ? <a href={done.prUrl} target="_blank" rel="noopener noreferrer" style={{ fontWeight: 500, color: 'var(--text-accent)', textDecoration: 'none', whiteSpace: 'nowrap' }}>{done.prLabel || 'the pull request'} ↗</a> : null}
        </div>
      ) : null}
      {done ? <Foot link={gh} open={openPill} /> : run ? (
        <>
          <Pipeline variant="mini" steps={run.steps} active={!quiet} />
          {run.now ? <div style={{ background: 'var(--surface-sunken)', borderRadius: 9, padding: '8px 9px', display: 'flex', flexDirection: 'column', gap: 3, fontSize: 12, color: 'var(--text-2)' }}>
            <b style={{ color: 'var(--text-1)', fontWeight: 500, display: 'flex', gap: 6 }}><span style={{ minWidth: 0 }}>{run.now.title}</span>{run.startedAt ? <span style={{ marginLeft: 'auto', fontWeight: 400 }}><RunClock run={run} /></span> : null}</b>{(run.now.lines || []).map((l, i) => <span key={i} style={{ overflowWrap: 'anywhere' }}>▸ {l}</span>)}
          </div> : null}
          {reopened.length ? <ReopenedLine numbers={reopened} /> : null}
          <Foot link={gh} open={openPill}>{onCancel ? <PillButton tone="danger" disabled={cancelDisabled} onClick={onCancel}>cancel run</PillButton> : null}{onResume ? <PillButton tone="primary" glyph="▶" onClick={onResume}>resume</PillButton> : null}{merge && run.state === 'ready' ? <PillButton tone="primary" onClick={merge} disabled={merging} title="merge the pull request on GitHub">{merging ? 'merging…' : run.label ? 'merge ' + run.label : 'merge'}</PillButton> : null}</Foot>
        </>
      ) : blocked ? (
        <>
          <LinkList name="waits on" items={waitsOn} />
          {blocks.length ? <LinkList name="blocks" items={blocks} /> : null}
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 11.5, color: 'var(--text-2)' }}><PillButton disabled glyph="▶">run</PillButton><span>Unlocks when {open.map((w) => '#' + w.number).join(' and ')} {open.length > 1 ? 'are' : 'is'} done.</span></div>
          <Foot link={gh} open={openPill} />
        </>
      ) : (
        <>
          {startWith ? <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-2)', background: 'var(--surface-sunken)', borderRadius: 9, padding: '7px 9px' }}>
            <span>{startWith.agent} writes, {startWith.reviewer} reviews</span>
            {onChange ? <CardLink onClick={onChange} style={{ marginLeft: 'auto' }}>Change…</CardLink> : null}
          </div> : null}
          <Foot link={gh} open={openPill}>{onRun ? <PillButton tone="primary" glyph="▶" onClick={onRun}>run</PillButton> : null}</Foot>
        </>
      )}
    </div>
    </CardTint.Provider>
  )
}
