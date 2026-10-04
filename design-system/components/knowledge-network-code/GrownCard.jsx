import React from 'react'
import { MaximizeMark } from '../group/VersionedGroup.jsx' // one square: Windows' maximize (owner 2026-10-04)
import { Pipeline } from './Pipeline.jsx'
import { RunChip, CardChip, BlockedMark, RunClock, runIsQuiet, StatusDot, CardLink, CARD_SELECTED, ReopenedLine } from './IssueCard.jsx'
import { PillButton } from '../chrome/PillButton.jsx'
import { IconButton } from '../chrome/IconButton.jsx'

function LinkList({ name, items }) {
  return <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}><span style={label}>{name}</span><div style={{ display: 'flex', flexDirection: 'column', padding: '4px 9px', borderRadius: 9, background: 'var(--surface-sunken)' }}>{items.map((w) => <Link key={w.number} {...w} />)}</div></div>
}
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
 * - **a run** (`run`) — a mini `Pipeline` and what the current step is doing now, with Stop (owner 2026-10-04:
 *   no Open button at the foot; the maximize square (`MaximizeMark`) in the top corner is the one way to open);
 * - **blocked** (`waitsOn` has an open item) — what it waits on and what it blocks, and Run
 *   LOCKED with its reason. A blocker that is done is struck through and does not count;
 * - **neither** — who will run it (`startWith`), Change… and ▶ Run. This and the popup's
 *   footer are the only two places a run starts.
 *
 * DONE (`done`, owner 2026-10-04, option B3): the softer ink and quiet chips, a grey "done" chip,
 * the hollow dot, and in place of the run body one line ("Merged as PR #231, closed 3 days ago.")
 * with a link to the pull request. No buttons: nothing on a closed card runs.
 *
 * The bark ring (`CARD_SELECTED`) says it is the selected card; pond would say running. ✕ shrinks it back to its `IssueCard` face.
 */
export function GrownCard({ number, title, priority, size, labels = [], summary, run, waitsOn = [], blocks = [], startWith, done, reopened = [], onOpen, onShrink, onRun, onStop, onChange, style }) {
  if (done) run = null
  const open = waitsOn.filter((w) => w.state !== 'done')
  const blocked = !done && open.length > 0
  const inReview = open.filter((w) => w.state === 'review').length
  const [now, setNow] = React.useState(() => Date.now())
  React.useEffect(() => { if (!(run && run.lastActivityAt)) return; const t = setInterval(() => setNow(Date.now()), 1000); return () => clearInterval(t) }, [run && run.lastActivityAt])
  const quiet = runIsQuiet(run, now)
  return (
    <div data-grown="" style={{
      boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: 12, borderRadius: 12, fontFamily: 'var(--font-ui)',
      background: blocked ? 'var(--surface-sunken-2)' : 'var(--surface-raised)', border: '1px solid ' + CARD_SELECTED.ring,
      boxShadow: '0 0 0 1px ' + CARD_SELECTED.ring + ', var(--lift-2)', ...style,
    }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        <span style={{ display: 'flex', alignItems: 'baseline', gap: 7 }}><span style={{ fontFamily: 'var(--font-mono)', whiteSpace: 'nowrap' }}><StatusDot state={done ? 'done' : run ? run.state : blocked ? 'blocked' : 'none'} />#{number}</span>
        {done ? <RunChip state="done" label={done.label} /> : run ? <RunChip state={run.state} label={run.label} /> : blocked ? <BlockedMark>{inReview ? inReview + ' of ' + open.length + ' in review' : 'blocked'}</BlockedMark> : <RunChip state="none" />}</span>
        <span style={{ marginLeft: 'auto', display: 'flex', gap: 4, alignSelf: 'center' }}><IconButton size={24} title="open" onClick={onOpen}><MaximizeMark /></IconButton><IconButton size={24} glyphSize={10} title="shrink back to the card" onClick={onShrink} /></span>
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
      ) : run ? (
        <>
          <Pipeline variant="mini" steps={run.steps} active={!quiet} />
          {run.now ? <div style={{ background: 'var(--surface-sunken)', borderRadius: 9, padding: '8px 9px', display: 'flex', flexDirection: 'column', gap: 3, fontSize: 12, color: 'var(--text-2)' }}>
            <b style={{ color: 'var(--text-1)', fontWeight: 500, display: 'flex', gap: 6 }}><span style={{ minWidth: 0 }}>{run.now.title}</span>{run.startedAt ? <span style={{ marginLeft: 'auto', fontWeight: 400 }}><RunClock run={run} /></span> : null}</b>{(run.now.lines || []).map((l, i) => <span key={i} style={{ overflowWrap: 'anywhere' }}>▸ {l}</span>)}
          </div> : null}
          {reopened.length ? <ReopenedLine numbers={reopened} /> : null}
          <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}><PillButton tone="danger" onClick={onStop}>stop run</PillButton></div>
        </>
      ) : blocked ? (
        <>
          <LinkList name="waits on" items={waitsOn} />
          {blocks.length ? <LinkList name="blocks" items={blocks} /> : null}
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 11.5, color: 'var(--text-2)' }}><PillButton disabled glyph="▶">run</PillButton><span>Unlocks when {open.map((w) => '#' + w.number).join(' and ')} {open.length > 1 ? 'are' : 'is'} done.</span></div>
        </>
      ) : (
        <>
          {startWith ? <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-2)', background: 'var(--surface-sunken)', borderRadius: 9, padding: '7px 9px' }}>
            <span>{startWith.agent} writes, {startWith.reviewer} reviews</span>
            <CardLink onClick={onChange} style={{ marginLeft: 'auto' }}>Change…</CardLink>
          </div> : null}
          <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}><PillButton tone="primary" glyph="▶" onClick={onRun}>run</PillButton></div>
        </>
      )}
    </div>
  )
}
