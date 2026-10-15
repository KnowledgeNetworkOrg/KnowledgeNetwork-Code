import React from 'react'
import { MinimizeMark } from '../group/VersionedGroup.jsx' // minimize at the top right; open went back to the foot (owner 2026-10-09)
import { Pipeline } from './Pipeline.jsx'
import { RunChip, CardChip, LabelChip, BlockedMark, RunClock, runIsQuiet, StatusDot, CardLink, CARD_SELECTED, ReopenedLine, CardNumber, CardAssignees, ASSIGNEE_MAX, cardClick, cardKey, cardPressNoWord, CARD_ASKS, CardTint } from './IssueCard.jsx'
import { PillButton } from '../chrome/PillButton.jsx'
import { LabelName } from '../graph/DomainDot.jsx'
import { IconButton } from '../chrome/IconButton.jsx'

function LinkList({ name, items }) {
  return <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}><span style={label}>{name}</span><div style={{ display: 'flex', flexDirection: 'column', padding: '4px 9px', borderRadius: 9, background: 'var(--surface-sunken)' }}>{items.map((w) => <Link key={w.number} {...w} />)}</div></div>
}
/** THE FOOT LINK'S LABEL ON A BOARD OF SEVERAL REPOSITORIES (owner 2026-10-05, on KC-010's question):
 *  the name alone ('foo'), or 'owner/name' only where two names clash ('alice/foo', 'bob/foo').
 *  Pass every repository on the board as 'owner/name'; returns { 'owner/name': label }, or {} when
 *  the board has one repository (then pass no `repository` at all). */
export function RepoLabels(fullNames) {
  const all = Array.from(new Set(fullNames || []))
  if (all.length < 2) return {}
  const short = (f) => f.slice(f.indexOf('/') + 1)
  const seen = {}
  all.forEach((f) => { seen[short(f)] = (seen[short(f)] || 0) + 1 })
  const out = {}
  all.forEach((f) => { out[f] = seen[short(f)] > 1 ? f : short(f) })
  return out
}
/** WHERE THE ISSUE LIVES (owner 2026-10-05, option B): a link at the foot's left, "GitHub ↗", or
 *  the repository's name when the host passes one. ONE LINE, NEVER WRAPS (owner 2026-10-05: a long
 *  name must not crowd the card): a name too long for the space is cut with "…" before the ↗, the
 *  full name in its tooltip, and the button beside it never shrinks. Underlined when lit. */
export function CardGitHubLink({ href, repository }) {
  const [lit, setLit] = React.useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" title={(repository ? repository + ': ' : '') + 'open the issue on GitHub, in a new tab'} onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} draggable={false} style={{ userSelect: 'none', WebkitUserSelect: 'none', minWidth: 0, display: 'flex', fontSize: 12, fontWeight: 500, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, whiteSpace: 'nowrap' }}><span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{repository || 'GitHub'}</span>&nbsp;↗</a>
}
/** the foot row: the GitHub link at the left, the card's buttons at the right, `open` last, so it
 *  sits in the bottom right corner (owner 2026-10-09). Drawn only if anything is in it */
function Foot({ link, open, children }) {
  const right = !!(children || open)
  if (!link && !right) return null
  return <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>{link}{right ? <span style={{ marginLeft: 'auto', flex: 'none', display: 'flex', gap: 6 }}>{children}{open}</span> : null}</div>
}
/* what a click on the grown card may land on without shrinking it: its buttons, links and fields */
const GROWN_INERT = 'button, a, input, select, textarea, label, summary, [role="button"], [role="tab"], [tabindex]'
function onControl(e) { const hit = e.target && e.target.closest ? e.target.closest(GROWN_INERT) : null; return !!hit && e.currentTarget.contains(hit) }
const label = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
/** one linked card in a list: a plain row, no box of its own (owner 2026-10-04: a border per row
 *  read as clutter past one row). `LinkList` gives the rows their one shared well. */
function Link({ number, title, where, state }) {
  const done = state === 'done'
  return (
    <div style={{ display: 'grid', gridTemplateColumns: 'auto minmax(0,1fr) auto', gap: 6, alignItems: 'baseline', fontSize: 12, padding: '3px 0' }}>
      <span style={{ fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-3)' }}>#{number}</span>
      <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', textDecoration: done ? 'line-through' : 'none', color: done ? 'var(--text-3)' : 'var(--text-1)' }}>{title}</span>
      {where || done ? <span style={{ fontSize: 11, whiteSpace: 'nowrap', color: done ? 'var(--accent-primary-ink)' : state === 'review' ? 'var(--text-walk)' : 'var(--text-3)' }}>{done ? 'done ✓' : where}</span> : null}
    </div>
  )
}

/**
 * A CARD, CLICKED: IT GROWS WHERE IT SITS (owner, 2026-10-03: "so people can see more info
 * quickly"). It grows taller, never wider, so the columns never move. It shows one of three
 * bodies, by what the card is doing:
 *
 * - **a run** (`run`) — a mini `Pipeline` and what the current step is doing now, with stop run;
 *   when the run is READY (finished, its pull request open), "merge PR #239" instead (owner
 *   2026-10-09: the merge was only in the popup, so people went to GitHub for it);
 * - **blocked** (`waitsOn` has an open item) — what it waits on and what it blocks, and Run
 *   LOCKED with its reason. A blocker that is done is struck through and does not count;
 * - **neither** — who will run it (`startWith`), Change… and ▶ Run. This and the popup's
 *   footer are the only two places a run starts.
 *
 * DONE (`done`, owner 2026-10-04, option B3): the softer ink, quiet priority and size chips, a grey "done" chip,
 * LABELS IN THEIR OWN COLOURS (owner 2026-10-15: a closed card already says it is done; its labels
 * still sort it, and the popup never greyed them),
 * the hollow dot, and in place of the run body one line ("Merged as PR #231.") with a link to the
 * pull request. NO LINE IS DRAWN WHEN THERE IS NOTHING TO SAY (owner 2026-10-15): a plain closed
 * issue shows only its "done" chip; the old "Closed." fallback repeated the chip on every card, and
 * a close date would repeat on every card too. No buttons but open: nothing on a closed card runs.
 *
 * OPEN IS BACK AT THE FOOT (owner 2026-10-09, replacing the maximize square of 2026-10-06): a quiet
 * "open" pill in the bottom right corner, after stop run or ▶ run, on every body, done included.
 * MINIMIZE stays alone at the top right (one line, `MinimizeMark`) and shrinks it back to its face.
 *
 * A CLICK ON THE CARD ITSELF SHRINKS IT; A DOUBLE-CLICK OPENS IT (owner 2026-10-09). A click
 * anywhere that is not a button, link or field (`GROWN_INERT`) calls `onShrink`, as minimize does;
 * a click that ends a text selection does not. A double-click calls `onOpen`, on the face or the
 * grown card alike: the face's first click grows it and the second lands here, or this card's
 * first click shrinks it and the second lands on the face. Either way the host's `onOpen` runs
 * once, for this card only (`cardClick` in IssueCard.jsx), and must leave the card GROWN.
 *
 * The bark ring, halo and lift (`CARD_SELECTED`) say it is the selected card, raised off the board; pond would say running. There is no ✕.
 *
 * WHERE IT LIVES (owner 2026-10-05, option B): `issueUrl` draws a link at the foot's left, beside
 * ▶ run or stop run: "GitHub ↗", or the repository's name when `repository` is passed. On a blocked
 * or done card its only neighbour is the open pill at the right. `assignees` draw as avatars in
 * the top row, before minimize (`CardAssignees`, owner 2026-10-05); nothing when nobody is. At most
 * three, then "+N" with the rest in its tooltip (`ASSIGNEE_MAX`, owner 2026-10-10).
 *
 * NO HANDLER, NO BUTTON (owner 2026-10-05): minimize, open, stop run, merge, ▶ run and Change… are drawn only when
 * their handler is passed. A button that does nothing is a fault. The blocked body's locked ▶ run is
 * the one exception: it is drawn disabled on purpose, with its reason.
 */
export function GrownCard({ number, title, priority, size, labels = [], assignees = [], summary, run, waitsOn = [], blocks = [], startWith, done, reopened = [], issueUrl, repository, onOpen, onShrink, onMerge, onRun, onStop, onChange, style }) {
  if (done) run = null
  const open = waitsOn.filter((w) => w.state !== 'done')
  const blocked = !done && open.length > 0
  // needs your answer: the amber face of the board card, kept when it grows (owner 2026-10-09)
  const asks = !!(run && run.state === 'asks')
  const inReview = open.filter((w) => w.state === 'review').length
  const [now, setNow] = React.useState(() => Date.now())
  React.useEffect(() => { if (!(run && run.lastActivityAt)) return; const t = setInterval(() => setNow(Date.now()), 1000); return () => clearInterval(t) }, [run && run.lastActivityAt])
  const quiet = runIsQuiet(run, now)
  // a merge in flight: the pill is disabled and says so, so a second press never asks twice
  const [merging, setMerging] = React.useState(false)
  const merge = onMerge ? () => {
    if (merging) return
    const p = onMerge()
    if (p && typeof p.then === 'function') { setMerging(true); p.then(() => setMerging(false), () => setMerging(false)) }
  } : null
  // stop run only while something is going: never on a ready or failed run
  const going = !!run && (run.state === 'running' || run.state === 'asks')
  // a card that IS its merged pull request: the done body's link already goes there (owner 2026-10-05)
  const gh = issueUrl && !(done && done.prUrl === issueUrl) ? <CardGitHubLink href={issueUrl} repository={repository} /> : null
  // the assignees sit in the top row, before minimize, 6px from it (owner 2026-10-05: beside the GitHub link
  // they read as part of it). At most ASSIGNEE_MAX, then "+N" (owner 2026-10-10): more pushed minimize out of the card
  const who = assignees && assignees.length ? <CardAssignees names={assignees} max={ASSIGNEE_MAX} /> : null
  const openPill = onOpen ? <PillButton onClick={onOpen} title="open the card">open</PillButton> : null
  const click = onShrink || onOpen ? (e) => {
    if (onControl(e)) return
    const s = window.getSelection && window.getSelection()
    if (e.detail < 2 && s && !s.isCollapsed && e.currentTarget.contains(s.anchorNode)) return
    cardClick(e, cardKey(repository, number, title), onShrink, onOpen)
  } : undefined
  return (
    <CardTint.Provider value={asks}>
    <div data-grown="" onClick={click} onMouseDown={onOpen ? (e) => { if (!onControl(e)) cardPressNoWord(e) } : undefined} style={{
      boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: 12, borderRadius: 12, fontFamily: 'var(--font-ui)',
      // a run's body wins over the blocked body below, so its amber face wins over the blocked grey too
      background: asks ? CARD_ASKS.face : blocked ? 'var(--surface-sunken-2)' : 'var(--surface-raised)', border: '1px solid ' + CARD_SELECTED.ring,
      boxShadow: CARD_SELECTED.shadow, ...style,
    }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        {/* THE TOP ROW GIVES WAY ON THE LEFT (owner 2026-10-09, KC-015's question, option A): the avatars and
            minimize never wrap (`flex: 'none'`); when the row is short, the run chip wraps under the number */}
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
          <Foot link={gh} open={openPill}>{onStop && going ? <PillButton tone="danger" onClick={onStop}>stop run</PillButton> : null}{merge && run.state === 'ready' ? <PillButton tone="primary" onClick={merge} disabled={merging} title="merge the pull request on GitHub">{merging ? 'merging…' : run.label ? 'merge ' + run.label : 'merge'}</PillButton> : null}</Foot>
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
