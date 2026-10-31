import { useEffect, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { RunChip, CardLink, STATUS_DOT } from './IssueCard'
import type { IssueCardRun } from './IssueCard'
import { PillButton } from './PillButton'
import { Caret } from './TreeRow'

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
  /** what is behind the event, opened in place. `lines` is mono and scrolls past `STEP_EVENT_DETAIL_MAX`; with `diff`, a leading "+" or "-" colours the line */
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
  /** the send button's word; default "send answer" */
  sendLabel?: ReactNode
  /** called with the trimmed answer. The box then says "Sent" until the step moves on */
  onSend?: (text: string) => void
  /** true while the host is still delivering: shows "Sent" instead of the box */
  sending?: boolean
  /** a second, quieter choice under the box, which asks once before it acts */
  ending?: StepEnding
}
/** The choice under the answer box that ends something rather than answering with words. */
export interface StepEnding {
  /** what it would end and what comes next, in the rule's own words */
  sentence: ReactNode
  /** why it cannot be pressed, or null when it can */
  refused?: string | null
  /** called only on the second press */
  onChoose: () => void
}
export interface StepFailure {
  /** what failed, in plain words: "git could not ask for a password". Never the raw error */
  sentence: ReactNode
  /** where: "cloning the repo into the working copy, 0:04 in" */
  where?: ReactNode
  /** the error's own lines, verbatim. Mono; scrolls past `STEP_EVENT_DETAIL_MAX` */
  lines?: string[]
  /** the likely cause and what to do, when the host knows it. Omit rather than guess */
  cause?: ReactNode
}
/** A row of small pills choosing which of a stop's parts the detail shows. The host owns the choice. */
export interface StepSwitcher {
  /** the group's name, read by a screen reader */
  label: string
  /** the choices, in order, each its own label */
  options: string[]
  /** the chosen option's label */
  chosen: string
  onChoose: (option: string) => void
}
export interface StepDetailProps {
  name: string
  state?: IssueCardRun['state']
  /** the chip's word when not the state's */
  label?: ReactNode
  round?: number
  /** labelled pairs: { label: 'agent', value: 'claude' } */
  facts?: Array<{ label: string; value: ReactNode }>
  /** a choice between the parts of one stop, drawn under the facts */
  switcher?: StepSwitcher
  /** shown only while running or paused */
  now?: { sentence: ReactNode; sub?: ReactNode }
  /** read only when `state` is "asks": the agent's question and the answer box */
  ask?: StepAsk
  /** read only when `state` is "failed": "what went wrong" in place of "now" */
  failure?: StepFailure
  /** oldest first; the component reverses them */
  events?: StepEvent[]
  /** what a finished step produced */
  children?: ReactNode
}

/** An opened event's detail scrolls past this height. 240 is chosen: about twelve lines of output,
 *  enough for a failing test's message and stack head without pushing the rest of the list away. */
export const STEP_EVENT_DETAIL_MAX = 240

/** How many events show before "Show all N events". 3 is chosen: enough to see the last move and
 *  what led to it, few enough that the "now" card stays the first thing read. */
export const STEP_DETAIL_SHOWN = 3

/** The answer box's height in rows. 3 is chosen: room for a sentence or two, the usual answer;
 *  the box grows by drag if someone has more to say. */
export const STEP_ANSWER_ROWS = 3

const DIFF_INK: Record<string, string> = { '+': 'var(--accent-primary-ink)', '-': 'var(--state-danger)' }

/** An event's tone paints only its outcome words, never the whole row. */
const TONE = { bad: 'var(--state-danger)', good: 'var(--accent-primary-ink)' }

/** One event row. With `detail` it is a button: hover lights it a step, a caret sits at its end,
 *  and the detail opens beneath it, indented to the text column, so the row keeps its place. */
function EventRow({ e, first, open, onToggle }: { e: StepEvent; first: boolean; open: boolean; onToggle: () => void }) {
  const [hot, setHot] = useState(false)
  const d = e.detail
  const has = !!d
  const row = (
    <>
      <span style={{ fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-3)' }}>{e.at}</span>
      <span style={{ fontSize: 11, fontWeight: 600, color: 'var(--text-2)' }}>{e.kind}</span>
      <span style={{ minWidth: 0, overflowWrap: 'anywhere', fontFamily: e.path ? 'var(--font-mono)' : undefined, fontSize: e.path ? 12 : undefined }}>{e.text}{e.outcome ? <span style={{ marginLeft: 6, color: (e.tone && TONE[e.tone]) || 'var(--text-2)' }}>{e.outcome}</span> : null}</span>
      <span style={{ fontSize: 11.5, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>{e.meta}</span>
      <span style={{ color: 'var(--text-3)', display: 'flex', justifyContent: 'center' }}>{has ? <Caret open={open} /> : null}</span>
    </>
  )
  const grid: CSSProperties = { display: 'grid', gridTemplateColumns: '44px 56px minmax(0,1fr) auto 12px', gap: 10, alignItems: 'baseline', padding: '7px 8px', margin: '0 -8px', fontSize: 13, lineHeight: 1.45, borderRadius: 6, color: 'var(--text-1)' }
  return (
    <div style={{ borderTop: first ? 0 : '1px solid var(--border-hair)' }}>
      {has ? (
        <button type="button" aria-expanded={open} onClick={onToggle} onMouseEnter={() => setHot(true)} onMouseLeave={() => setHot(false)}
          style={{ ...grid, width: 'calc(100% + 16px)', border: 0, font: 'inherit', textAlign: 'left', cursor: 'pointer', background: hot ? 'var(--surface-hover)' : 'transparent' }}>{row}</button>
      ) : <div style={grid}>{row}</div>}
      {d && open ? (
        <div style={{ margin: '2px 0 10px 120px', display: 'flex', flexDirection: 'column', gap: 6 }}>
          {d.note ? <span style={{ fontSize: 12.5, color: 'var(--text-2)', lineHeight: 1.5 }}>{d.note}</span> : null}
          {d.lines && d.lines.length ? (
            <pre style={{ margin: 0, maxHeight: STEP_EVENT_DETAIL_MAX, overflowY: 'auto', padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-raised)', fontFamily: 'var(--font-mono)', fontSize: 11.5, lineHeight: 1.55, color: 'var(--text-1)', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>
              {d.lines.map((l, i) => <div key={i} style={{ color: d.diff ? DIFF_INK[l[0]] || 'var(--text-2)' : undefined }}>{l || ' '}</div>)}
            </pre>
          ) : null}
        </div>
      ) : null}
    </div>
  )
}

/** The answer box appears only while the step NEEDS AN ANSWER, never as a steering box while it
 *  runs: that would promise the agent is listening mid-step. Send is disabled while the box is
 *  empty, Ctrl/Cmd+Enter sends, and after a send the box closes and says so until the host moves the step on. */
function AnswerBox({ ask }: { ask: StepAsk }) {
  const [text, setText] = useState('')
  const [sent, setSent] = useState(false)
  const [chosen, setChosen] = useState(false)
  const [focus, setFocus] = useState(false)
  const [confirming, setConfirming] = useState(false)
  // The trigger is replaced by the confirmation, so focus is placed by hand and given back on "keep answering".
  const triggerBox = useRef<HTMLSpanElement>(null)
  const confirmBox = useRef<HTMLDivElement>(null)
  const wasConfirming = useRef(false)
  useEffect(() => {
    if (confirming) confirmBox.current?.querySelector('button')?.focus()
    else if (wasConfirming.current) triggerBox.current?.querySelector('button')?.focus()
    wasConfirming.current = confirming
  }, [confirming])
  const send = () => { const t = text.trim(); if (!t) return; setSent(true); ask.onSend?.(t) }
  if (sent || ask.sending) return <span style={{ fontSize: 13, color: 'var(--text-2)' }}>Sent. The step goes on once the agent has your answer.</span>
  if (chosen) return <span style={{ fontSize: 13, color: 'var(--text-2)' }}>Sent. The run goes on.</span>
  const ending = ask.ending
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginTop: 4 }}>
      <textarea value={text} rows={STEP_ANSWER_ROWS} placeholder={ask.placeholder || 'Your answer'} aria-label="Your answer"
        onChange={(e) => setText(e.target.value)} onFocus={() => setFocus(true)} onBlur={() => setFocus(false)}
        onKeyDown={(e) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); send() } }}
        style={{ boxSizing: 'border-box', width: '100%', resize: 'vertical', padding: '9px 11px', font: 'inherit', fontSize: 13.5, lineHeight: 1.5, color: 'var(--text-1)', background: 'var(--surface-raised)', border: '1px solid ' + (focus ? 'var(--border-strong)' : 'var(--border-rule)'), borderRadius: 8, outline: 'none' }} />
      <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
        <span style={{ marginRight: 'auto', fontSize: 12, color: 'var(--text-3)' }}>{ask.where || 'Posted on the issue as a comment.'}</span>
        <PillButton tone="primary" disabled={!text.trim()} onClick={send}>{ask.sendLabel || 'send answer'}</PillButton>
      </div>
      {ending ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6, paddingTop: 8, borderTop: '1px solid var(--border-hair)', fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>
          {ending.refused ? (
            <>
              <span>{ending.sentence}</span>
              <span style={{ color: 'var(--text-3)' }}>{ending.refused}</span>
              <span><PillButton size="sm" disabled title={ending.refused}>continue anyway</PillButton></span>
            </>
          ) : confirming ? (
            <div ref={confirmBox} role="group" aria-label="confirm continue anyway" style={{ display: 'flex', flexDirection: 'column', gap: 6, padding: '8px 10px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-paper)' }}>
              <span>{ending.sentence}</span>
              <div style={{ display: 'flex', gap: 8 }}>
                <PillButton size="sm" tone="primary" onClick={() => { setChosen(true); ending.onChoose() }}>continue anyway</PillButton>
                <PillButton size="sm" onClick={() => setConfirming(false)}>keep answering</PillButton>
              </div>
            </div>
          ) : (
            <>
              <span>{ending.sentence}</span>
              <span ref={triggerBox}><PillButton size="sm" onClick={() => setConfirming(true)}>continue anyway</PillButton></span>
            </>
          )}
        </div>
      ) : null}
    </div>
  )
}

function LiveDot({ fill = 'var(--accent-primary)' }: { fill?: string }) {
  return <span aria-hidden="true" style={{ display: 'inline-block', width: 8, height: 8, borderRadius: '50%', background: fill, marginRight: 8, verticalAlign: 'middle', position: 'relative', top: -2 }} />
}

/**
 * The selected step's detail, the popup's body for one stop. Top to bottom: the heading with its
 * state chip; facts as labelled pairs; a stop with parts, the switch between them; while running
 * or paused, ONE plain sentence on a raised
 * card with a live dot, which is the first thing read (the latest event stands in without `now`);
 * for a step that needs an answer, that card holds the agent's question and the answer box; for a
 * failed step, "what went wrong" in its place; `children`, what a finished step produced; and the
 * step's events, newest first, cut to `STEP_DETAIL_SHOWN`.
 *
 * The failure sits on the same raised card as "now", never a red box: the dot carries the alarm.
 * Events sit on the paper, never in a grey sunken box, which read as "ignore this". One event
 * opens at a time so the list stays a list.
 */
export function StepDetail({ name, state, label, round, facts = [], switcher, now, ask, failure, events = [], children }: StepDetailProps) {
  const [all, setAll] = useState(false)
  const [open, setOpen] = useState(-1)
  const live = state === 'running' || state === 'asks'
  const newest = events.slice().reverse()
  const shown = all ? newest : newest.slice(0, STEP_DETAIL_SHOWN)
  const fallback = !now && live && newest[0] ? { sentence: newest[0].kind + ' ' + (typeof newest[0].text === 'string' ? newest[0].text : '') } : null
  const asking = state === 'asks' && ask ? ask : null
  const n: { sentence: ReactNode; sub?: ReactNode } | null = asking ? { sentence: asking.question, sub: asking.context } : now || fallback
  const sl: CSSProperties = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16, fontFamily: 'var(--font-ui)', color: 'var(--text-1)', minWidth: 0 }}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        {/* Centred, not on the baseline: on a shared baseline the 11px pill's box hangs below the 16px name's, because a small line box sits low. */}
        <div data-part="step-head" style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <span style={{ fontSize: 16, fontWeight: 600, lineHeight: 1.3 }}>{name}{(round ?? 0) > 1 ? ' ×' + round : ''}</span>
          {state ? <span style={{ display: 'flex' }}><RunChip state={state} label={label} /></span> : null}
        </div>
        {facts.length ? <div style={{ display: 'flex', flexWrap: 'wrap', gap: '6px 22px', fontSize: 12, color: 'var(--text-3)' }}>{facts.map((f) => <span key={f.label}>{f.label}<b style={{ color: 'var(--text-1)', fontWeight: 500, marginLeft: 5 }}>{f.value}</b></span>)}</div> : null}
        {switcher ? (
          <div role="group" aria-label={switcher.label} style={{ display: 'flex', gap: 6 }}>
            {switcher.options.map((option) => (
              <PillButton key={option} size="sm" selected={option === switcher.chosen} onClick={() => switcher.onChoose(option)}>{option}</PillButton>
            ))}
          </div>
        ) : null}
      </div>
      {live && n ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6, padding: '14px 16px', border: '1px solid var(--border-rule)', borderRadius: 12, background: 'var(--surface-raised)' }}>
          <span style={sl}>{asking ? (asking.who ? asking.who + ' asks you' : 'the agent asks you') : 'now'}</span>
          <span style={{ fontSize: 18, fontWeight: 600, lineHeight: 1.3, overflowWrap: 'anywhere' }}><LiveDot fill={state === 'asks' ? STATUS_DOT.you.fill : undefined} />{n.sentence}</span>
          {n.sub ? <span style={{ fontSize: 13, color: 'var(--text-2)', overflowWrap: 'anywhere' }}>{n.sub}</span> : null}
          {asking ? <AnswerBox key={String(asking.question)} ask={asking} /> : null}
        </div>
      ) : null}
      {state === 'failed' && failure ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6, padding: '14px 16px', border: '1px solid var(--border-rule)', borderRadius: 12, background: 'var(--surface-raised)' }}>
          <span style={sl}>what went wrong</span>
          <span style={{ fontSize: 18, fontWeight: 600, lineHeight: 1.3, overflowWrap: 'anywhere' }}><LiveDot fill={STATUS_DOT.stop.fill} />{failure.sentence}</span>
          {failure.where ? <span style={{ fontSize: 13, color: 'var(--text-2)', overflowWrap: 'anywhere' }}>{failure.where}</span> : null}
          {failure.lines && failure.lines.length ? <pre style={{ margin: '6px 0 0', maxHeight: STEP_EVENT_DETAIL_MAX, overflowY: 'auto', padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-paper)', fontFamily: 'var(--font-mono)', fontSize: 11.5, lineHeight: 1.55, color: 'var(--text-1)', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{failure.lines.join('\n')}</pre> : null}
          {failure.cause ? <span style={{ fontSize: 13, lineHeight: 1.5, color: 'var(--text-1)', marginTop: 4 }}><b style={{ fontWeight: 600 }}>Likely cause: </b>{failure.cause}</span> : null}
        </div>
      ) : null}
      {children}
      {events.length ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
          <span style={sl}>{live ? 'so far in this step' : 'what happened'}</span>
          <div style={{ display: 'flex', flexDirection: 'column' }}>
            {shown.map((e, i) => {
              const k = events.length - 1 - i
              return <EventRow key={k} e={e} first={!i} open={open === k} onToggle={() => setOpen(open === k ? -1 : k)} />
            })}
          </div>
          {newest.length > STEP_DETAIL_SHOWN ? <CardLink onClick={() => setAll(!all)} style={{ alignSelf: 'flex-start', fontSize: 12.5 }}>{all ? 'Show the latest ' + STEP_DETAIL_SHOWN : 'Show all ' + newest.length + ' events'}</CardLink> : null}
        </div>
      ) : null}
    </div>
  )
}
