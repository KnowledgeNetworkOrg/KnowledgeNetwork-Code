import { useEffect, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { MaximizeMark, MinimizeMark } from './VersionedGroup'
import { Pipeline } from './Pipeline'
import type { PipelineStep } from './Pipeline'
import { RunChip, CardChip, BlockedMark, RunClock, runIsQuiet, StatusDot, CardLink, CARD_SELECTED, ReopenedLine, CardNumber, CardAssignees } from './IssueCard'
import type { IssueCardRun } from './IssueCard'
import { PillButton } from './PillButton'
import { IconButton } from './IconButton'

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
  labels?: string[]
  /** the issue's assignees, GitHub logins: a row of avatars in the top row, before minimize and maximize, no text; empty draws nothing */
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
  /** the issue's URL: draws a link at the foot's left, "GitHub ↗", beside ▶ run or cancel run. Pass it on every card that has an issue; a draft has none */
  issueUrl?: string
  /** the repository's label, passed ONLY when the board spans more than one: take it from `RepoLabels(everyRepoOnTheBoard)[thisRepo]`, the name alone ("KnowledgeNetwork-Code") or "owner/name" only where two names clash. Never build it yourself. The link reads it instead of "GitHub". A done card whose `done.prUrl` equals `issueUrl` draws no foot link: the done body links that page. On one line, cut with … when too long, so never wrap or shorten it yourself */
  repository?: string
  /** each button is drawn only when its handler is passed: a button that does nothing is a fault. `onShrink` is the minimize line, `onOpen` the maximize square */
  onOpen?: () => void
  onShrink?: () => void
  onRun?: () => void
  onCancel?: () => void
  /** a paused run's way back to its decision: drawn beside cancel run, only on a run that is paused */
  onResume?: () => void
  onChange?: () => void
  style?: Record<string, string | number>
  /** the issue is CLOSED on GitHub, never a column name: softer ink, quiet chips, a grey "done" chip, one line and a link to the pull request, and no buttons. `run` and `waitsOn` are ignored */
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

/** The foot row: the GitHub link at the left, the card's button at the right. Drawn only if either exists. */
function Foot({ link, children }: { link?: ReactNode; children?: ReactNode }) {
  if (!link && !children) return null
  return <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>{link}{children ? <span style={{ marginLeft: 'auto', flex: 'none', display: 'flex', gap: 6 }}>{children}</span> : null}</div>
}

/**
 * A card, clicked: it grows where it sits, taller and never wider, so the columns never move. It
 * shows one of three bodies, by what the card is doing:
 *
 * - a run (`run`): a mini `Pipeline` and what the current step is doing now, with Cancel, and
 *   Resume while it is paused;
 * - blocked (`waitsOn` has an open item): what it waits on and what it blocks, and Run locked
 *   with its reason. A done blocker is struck through and does not count;
 * - neither: who will run it (`startWith`), Change… and ▶ Run. This and the popup's footer are
 *   the only two places a run starts.
 *
 * Minimize and maximize sit in the top corner, in Windows' order: minimize (one line) shrinks the
 * card back to its face, maximize (one square) opens the popup. There is no ✕. Done keeps the same
 * ink as its board face, so opening it never changes its colours. The bark ring, halo and lift
 * (`CARD_SELECTED`) say it is raised, never pond: pond means running in this app.
 *
 * Where it lives: `issueUrl` draws a link at the foot's left, beside ▶ run or cancel run, "GitHub ↗"
 * or the repository's name when `repository` is passed. On a blocked or done card, whose foot holds
 * no button, it is the foot alone. `assignees` draw as avatars in the top row, before minimize and
 * maximize; nothing when nobody is.
 *
 * No handler, no button: minimize, maximize, cancel run, resume, ▶ run and Change… are drawn only
 * when their handler is passed, since a button that does nothing is a fault. The blocked body's
 * locked ▶ run is the one exception: it is drawn disabled on purpose, with its reason.
 */
export function GrownCard({ number, title, priority, size, labels = [], assignees = [], summary, run: runProp, waitsOn = [], blocks = [], startWith, done, reopened = [], issueUrl, repository, onOpen, onShrink, onRun, onCancel, onResume, onChange, style }: GrownCardProps) {
  const run = done ? undefined : runProp
  const open = waitsOn.filter((w) => w.state !== 'done')
  const blocked = !done && open.length > 0
  const inReview = open.filter((w) => w.state === 'review').length
  const [now, setNow] = useState(() => Date.now())
  const activityAt = run?.lastActivityAt
  useEffect(() => {
    if (!activityAt) return
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(t)
  }, [activityAt])
  const quiet = runIsQuiet(run, now)
  // A card that is its merged pull request: the done body's link already goes there.
  const gh = issueUrl && !(done && done.prUrl === issueUrl) ? <CardGitHubLink href={issueUrl} repository={repository} /> : null
  // Minimize and maximize touch (gap 0): each 24px box already carries air round its glyph, and the avatars keep 6px before them.
  const who = assignees.length ? <CardAssignees names={assignees} /> : null
  return (
    <div data-grown="" style={{
      boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: 12, borderRadius: 12, fontFamily: 'var(--font-ui)',
      background: blocked ? 'var(--surface-sunken-2)' : 'var(--surface-raised)', border: '1px solid ' + CARD_SELECTED.ring,
      boxShadow: CARD_SELECTED.shadow, ...(style as CSSProperties),
    }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        {/* The top row gives way on the left: the avatars and minimize/maximize never wrap, and when
            the row is short the run chip wraps under the number. */}
        <span data-top-left="" style={{ display: 'flex', alignItems: 'baseline', gap: 7, minWidth: 0, flexWrap: 'wrap' }}><span style={{ fontFamily: 'var(--font-mono)', whiteSpace: 'nowrap' }}><StatusDot state={done ? 'done' : run ? run.state : blocked ? 'blocked' : 'none'} /><CardNumber number={number} /></span>
        {done ? <RunChip state="done" label={done.label} /> : run ? <RunChip state={run.state} label={run.label} /> : blocked ? <BlockedMark>{inReview ? inReview + ' of ' + open.length + ' in review' : 'blocked'}</BlockedMark> : <RunChip state="none" />}</span>
        {who || onOpen || onShrink ? <span data-top-right="" style={{ marginLeft: 'auto', flex: 'none', display: 'flex', alignItems: 'center', gap: 0, alignSelf: 'center' }}>{who ? <span style={{ marginRight: onOpen || onShrink ? 6 : 0 }}>{who}</span> : null}{onShrink ? <IconButton size={24} title="minimize to the card face" onClick={onShrink}><MinimizeMark /></IconButton> : null}{onOpen ? <IconButton size={24} title="maximize" onClick={onOpen}><MaximizeMark /></IconButton> : null}</span> : null}
      </div>
      <div style={{ fontSize: 14, fontWeight: 500, lineHeight: 1.4, color: blocked || done ? 'var(--text-2)' : 'var(--text-1)', overflowWrap: 'anywhere' }}>{title}</div>
      <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
        {priority ? <CardChip tone="priority" quiet={!!done}>{priority}</CardChip> : null}{size ? <CardChip tone="size" quiet={!!done}>{size}</CardChip> : null}{labels.map((l) => <CardChip key={l} quiet={!!done}>{l}</CardChip>)}
      </div>
      {summary && !blocked ? <div style={{ fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>{summary}</div> : null}
      {!blocked && blocks.length ? <LinkList name="blocks" items={blocks} /> : null}
      {done ? (
        <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, flexWrap: 'wrap', fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>
          <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>{done.line || 'Closed.'}{done.total ? <><br />{done.total}</> : null}</span>
          {done.prUrl ? <a href={done.prUrl} target="_blank" rel="noopener noreferrer" style={{ fontWeight: 500, color: 'var(--text-accent)', textDecoration: 'none', whiteSpace: 'nowrap' }}>{done.prLabel || 'the pull request'} ↗</a> : null}
        </div>
      ) : null}
      {done ? <Foot link={gh} /> : run ? (
        <>
          <Pipeline variant="mini" steps={run.steps} active={!quiet} />
          {run.now ? <div style={{ background: 'var(--surface-sunken)', borderRadius: 9, padding: '8px 9px', display: 'flex', flexDirection: 'column', gap: 3, fontSize: 12, color: 'var(--text-2)' }}>
            <b style={{ color: 'var(--text-1)', fontWeight: 500, display: 'flex', gap: 6 }}><span style={{ minWidth: 0 }}>{run.now.title}</span>{run.startedAt ? <span style={{ marginLeft: 'auto', fontWeight: 400 }}><RunClock run={run} /></span> : null}</b>{(run.now.lines || []).map((l, i) => <span key={i} style={{ overflowWrap: 'anywhere' }}>▸ {l}</span>)}
          </div> : null}
          {reopened.length ? <ReopenedLine numbers={reopened} /> : null}
          <Foot link={gh}>{onCancel ? <PillButton tone="danger" onClick={onCancel}>cancel run</PillButton> : null}{onResume ? <PillButton tone="primary" glyph="▶" onClick={onResume}>resume</PillButton> : null}</Foot>
        </>
      ) : blocked ? (
        <>
          <LinkList name="waits on" items={waitsOn} />
          {blocks.length ? <LinkList name="blocks" items={blocks} /> : null}
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 11.5, color: 'var(--text-2)' }}><PillButton disabled glyph="▶">run</PillButton><span>Unlocks when {open.map((w) => '#' + w.number).join(' and ')} {open.length > 1 ? 'are' : 'is'} done.</span></div>
          <Foot link={gh} />
        </>
      ) : (
        <>
          {startWith ? <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-2)', background: 'var(--surface-sunken)', borderRadius: 9, padding: '7px 9px' }}>
            <span>{startWith.agent} writes, {startWith.reviewer} reviews</span>
            {onChange ? <CardLink onClick={onChange} style={{ marginLeft: 'auto' }}>Change…</CardLink> : null}
          </div> : null}
          <Foot link={gh}>{onRun ? <PillButton tone="primary" glyph="▶" onClick={onRun}>run</PillButton> : null}</Foot>
        </>
      )}
    </div>
  )
}
