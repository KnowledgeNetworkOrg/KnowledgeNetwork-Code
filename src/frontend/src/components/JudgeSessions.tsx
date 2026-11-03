import { useState } from 'react'
import type { JudgeSession, JudgeSituation, Run } from '../api/runs'
import { COLUMN_SORT_METRICS, SortMark } from '../ds/components'
import { judgeSessionLine } from './judgeSessionLine'
import { orderJudgeSessions } from './judgeSessionOrder'

const LABEL = 'text-[10.5px] font-semibold tracking-wide text-ink-3 uppercase'

const situationName = (situation: JudgeSituation) =>
  situation.criterion === 'other' ? `other: ${situation.proposedName ?? 'unnamed'}` : situation.criterion

const lineOf = (session: JudgeSession, run: Run) => {
  const { when, moment, step, outcome, cost } = judgeSessionLine(session, run)

  return [when, moment, step, outcome, ...(cost === null ? [] : [cost])].join(' · ')
}

function FileList({ label, files }: { label: string; files: string[] }) {
  if (files.length === 0) return null

  return (
    <div>
      <span className={LABEL}>{label}</span>
      <ul className="mt-1 list-disc pl-5 font-mono text-[12px] leading-relaxed text-ink-2">
        {files.map((file) => (
          <li key={file}>{file}</li>
        ))}
      </ul>
    </div>
  )
}

function SituationList({ session }: { session: JudgeSession }) {
  // A reading of an answer keeps each question it found open as a situation, which is no situation.
  const stillOpen = session.situations.filter((situation) => situation.stillOpen !== null)
  const situations = session.situations.filter((situation) => situation.stillOpen === null)

  if (session.situations.length === 0 && session.filesLeft.length === 0 && session.filesPutBack.length === 0) {
    return (
      <p className="ml-4 pb-3 pl-4 text-[12.5px] text-ink-3">
        {session.outcome === null ? 'Nothing recorded yet.' : 'Nothing recorded.'}
      </p>
    )
  }

  return (
    <div className="ml-4 flex flex-col gap-3 border-l border-hair py-1 pb-3 pl-4">
      {stillOpen.length > 0 && (
        <ul className="flex flex-col gap-1 text-[13px] leading-relaxed text-ink-2">
          {stillOpen.map((press) => (
            <li key={press.stillOpen}>
              still open: {press.stillOpen}, {press.seen}
            </li>
          ))}
        </ul>
      )}

      {situations.length > 0 && (
        <ul className="flex flex-col gap-2">
          {situations.map((situation, index) => (
            <li key={index} className="rounded-lg border border-rule bg-raised px-3.5 py-3">
              <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
                <span className={LABEL}>{situationName(situation)}</span>
                {situation.writtenBy === 'tool' && (
                  <span className="text-[11px] text-ink-3">written by the tool</span>
                )}
                {situation.asked && <span className="text-[11px] text-ink-3">asked the person</span>}
              </div>
              <p className="mt-1.5 text-[13px] leading-relaxed text-ink-2">{situation.seen}</p>
              <blockquote className="mt-2 border-l-2 border-rule pl-3 text-[12.5px] leading-relaxed whitespace-pre-wrap text-ink-2">
                {situation.evidence}
              </blockquote>
            </li>
          ))}
        </ul>
      )}

      <FileList label="files left" files={session.filesLeft} />
      <FileList label="files put back" files={session.filesPutBack} />
    </div>
  )
}

/**
 * The run's conflict judge sessions, under its steps: the pick of agent and model, then one line per
 * session that opens onto what it named and what it left behind. Nothing for a run with no judge and
 * no sessions. The judge is not a step, so the board's strip of steps never shows it.
 */
export function JudgeSessions({ run, sessions }: { run: Run; sessions: JudgeSession[] }) {
  const [newest, setNewest] = useState(true)

  if (run.judge === null && sessions.length === 0) return null

  const pick =
    run.judge === null ? null : `${run.judge.agent} · ${run.judge.model || 'its configured model'}`
  const sortable = sessions.length > 1
  const sortWords = newest
    ? 'Newest first. Press to read them oldest first.'
    : 'Oldest first. Press to read them newest first.'

  return (
    <section className="mt-6 border-t border-hair pt-4">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h4 className="text-sm font-medium text-ink-1">Conflict judge</h4>
        {(pick !== null || sortable) && (
          <div className="flex items-center gap-2">
            {pick !== null && <span className="text-xs text-ink-3">{pick}</span>}
            {sortable && (
              <button
                type="button"
                title={sortWords}
                aria-label={sortWords}
                onClick={() => setNewest(!newest)}
                className="flex shrink-0 items-center justify-center rounded-full border border-moss-400 bg-primary-wash text-primary-ink"
                style={{ width: COLUMN_SORT_METRICS.button, height: COLUMN_SORT_METRICS.button }}
              >
                <SortMark newest={newest} />
              </button>
            )}
          </div>
        )}
      </div>

      {sessions.length > 0 && (
        <ul className="mt-2 flex flex-col">
          {orderJudgeSessions(sessions, newest ? 'newest' : 'oldest').map((session) => (
            <li key={`${session.runId}-${session.number}`} className="border-t border-hair first:border-t-0">
              <details>
                <summary className="cursor-pointer px-1 py-2 text-[13px] leading-relaxed text-ink-2 hover:bg-hover">
                  {lineOf(session, run)}
                </summary>
                <SituationList session={session} />
              </details>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
