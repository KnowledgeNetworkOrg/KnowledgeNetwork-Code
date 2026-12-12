import { useLayoutEffect, useRef } from 'react'
import { PillButton, Spinner } from '../../ds/components'
import { commandsLine, NEVER_FINISHED, replyNote, spendingLine } from './chatWords'
import { isNearBottom } from './chatDraft'
import type { ThreadRow } from './chatThread'

const COST_TITLE =
  "Each cost is the agent's own estimate at pay-as-you-go prices, not a bill. On a subscription it measures use, not spend."

/** The chat's messages, scrolled on their own and kept at the end only while reading there. */
export function ChatMessages({
  rows,
  onStop,
  fill = false,
}: {
  rows: ThreadRow[]
  onStop: () => void
  fill?: boolean
}) {
  const box = useRef<HTMLDivElement>(null)
  const following = useRef(true)

  useLayoutEffect(() => {
    const element = box.current
    if (element === null || !following.current) return

    element.scrollTop = element.scrollHeight
  }, [rows])

  return (
    <div
      ref={box}
      role="log"
      aria-label="Chat"
      aria-live="off"
      tabIndex={0}
      onScroll={(event) => {
        following.current = isNearBottom(event.currentTarget)
      }}
      style={{
        display: 'flex',
        flexDirection: 'column',
        gap: 10,
        maxHeight: fill ? undefined : 360,
        flex: fill ? '1 1 auto' : undefined,
        minHeight: 0,
        overflowY: 'auto',
        padding: '2px 2px 2px 0',
      }}
    >
      {rows.length === 0 ? (
        <p style={{ margin: 0, fontSize: 12.5, color: 'var(--text-3)' }}>Nothing has been asked yet.</p>
      ) : (
        rows.map((row) => {
          const note = replyNote(row.state)
          const text = row.state === 'NeverAnswered' ? NEVER_FINISHED : row.text
          const commands = commandsLine(row.commands)
          const spending = spendingLine({ usage: row.usage, sizeInDollars: row.sizeInDollars })

          return (
            <div key={row.number}>
              <div
                style={{
                  display: 'flex',
                  alignItems: 'baseline',
                  gap: 6,
                  fontSize: 11.5,
                  color: 'var(--text-3)',
                }}
              >
                <span style={{ fontWeight: 'var(--fw-semibold)' }}>
                  {row.speaker === 'Person' ? 'You' : 'Assistant'}
                </span>
                {note !== null && <span>{note}</span>}
              </div>

              {text !== '' && (
                <div
                  style={{
                    marginTop: 2,
                    fontSize: 13.5,
                    lineHeight: 1.5,
                    color: 'var(--text-1)',
                    whiteSpace: 'pre-wrap',
                    overflowWrap: 'anywhere',
                  }}
                >
                  {text}
                </div>
              )}

              {row.state === 'Writing' && (
                <div
                  style={{
                    display: 'flex',
                    alignItems: 'center',
                    gap: 6,
                    marginTop: 4,
                    fontSize: 12,
                    color: 'var(--text-3)',
                  }}
                >
                  <Spinner size={12} />
                  <span>writing…</span>
                </div>
              )}

              {row.state === 'Writing' && (
                <div style={{ marginTop: 6 }}>
                  <PillButton size="sm" tone="danger" onClick={onStop}>
                    stop
                  </PillButton>
                </div>
              )}

              {commands !== null && (
                <div style={{ marginTop: 4, fontSize: 12, color: 'var(--text-3)' }}>{commands}</div>
              )}

              {spending !== null && (
                <div title={COST_TITLE} style={{ marginTop: 2, fontSize: 11.5, color: 'var(--text-3)' }}>
                  {spending}
                </div>
              )}
            </div>
          )
        })
      )}
    </div>
  )
}
