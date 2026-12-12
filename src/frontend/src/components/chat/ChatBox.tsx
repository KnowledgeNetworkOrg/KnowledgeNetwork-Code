import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { LoadingLine, Notice, PillButton } from '../../ds/components'
import type { ChatPlaceRef } from '../../api/chats'
import { useChat } from '../../hooks/useChat'
import { ChatComposer } from './ChatComposer'
import { ChatMessages } from './ChatMessages'
import { EarlierChats } from './EarlierChats'
import { nextDraft } from './chatDraft'
import { CHAT_HELP, NO_AGENT_SENTENCE } from './chatWords'

/**
 * A chat at a place: what is stored, a reply arriving a block at a time, and the actions around
 * them. It knows only the place and the chat addresses, so a board place can mount it too.
 */
export function ChatBox({
  place,
  heading,
  starters = [],
  title = null,
  settingsTo,
  onSent,
  onHide,
  withHistory = true,
  fill = false,
}: {
  place: ChatPlaceRef
  heading?: string
  starters?: string[]
  title?: string | null
  settingsTo?: string
  onSent?: () => void
  onHide?: () => void
  withHistory?: boolean
  fill?: boolean
}) {
  const chat = useChat(place, { title, onSent })
  const [draft, setDraft] = useState('')
  const oldStarter = useRef<string | null>(null)

  const firstStarter = starters[0] ?? ''
  const seed = chat.rows.length === 0 && firstStarter !== '' ? firstStarter : null

  useEffect(() => {
    const previous = oldStarter.current
    setDraft((current) => nextDraft(current, previous, seed))
    oldStarter.current = seed
  }, [seed])

  const submit = (words: string) => {
    void chat.send(words).then((sent) => {
      if (sent) setDraft('')
    })
  }

  const fresh = () => {
    void chat.startFresh().then((done) => {
      if (!done) return

      const starter = starters[0] ?? ''
      setDraft(starter)
      oldStarter.current = starter === '' ? null : starter
    })
  }

  const nothingSaid = chat.rows.length === 0

  return (
    <section
      aria-label={heading ?? 'Chat'}
      style={{
        display: 'flex',
        flexDirection: 'column',
        gap: 10,
        height: fill ? '100%' : undefined,
        minHeight: fill ? 0 : undefined,
        padding: 12,
        border: '1px solid var(--border-hair)',
        borderRadius: 'var(--radius-md)',
        background: 'var(--surface-raised)',
      }}
    >
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 10 }}>
        {heading !== undefined && (
          <h3 style={{ margin: 0, fontSize: 14, color: 'var(--text-1)' }}>{heading}</h3>
        )}
        <span
          style={{
            marginLeft: 'auto',
            fontSize: 11.5,
            color: 'var(--text-3)',
            whiteSpace: 'nowrap',
          }}
        >
          {chat.uses !== null ? `${chat.uses.agent}, ${chat.uses.model}` : ''}
        </span>
        {withHistory && (
          <PillButton
            size="sm"
            tone="ghost"
            title="Set this chat aside and begin an empty one. The earlier chat is kept and can be read."
            disabled={chat.writing || nothingSaid || chat.viewing !== null}
            onClick={fresh}
          >
            start fresh
          </PillButton>
        )}
        {onHide !== undefined && (
          <PillButton size="sm" tone="ghost" onClick={onHide}>
            hide chat
          </PillButton>
        )}
      </div>

      <details>
        <summary style={{ cursor: 'pointer', fontSize: 12, color: 'var(--text-3)' }}>
          About this chat
        </summary>
        <p style={{ margin: '6px 0 0', fontSize: 12, lineHeight: 1.5, color: 'var(--text-2)' }}>
          {CHAT_HELP}
        </p>
      </details>

      {chat.status === 'loading' && <LoadingLine size="sm">Reading the chat…</LoadingLine>}

      {chat.status === 'failed' && (
        <Notice tone="danger" size="sm" title="Could not read the chat">
          <span style={{ display: 'block' }}>{chat.failure}</span>
          <span style={{ display: 'block', marginTop: 8 }}>
            <PillButton size="sm" onClick={chat.tryAgain}>
              try again
            </PillButton>
          </span>
        </Notice>
      )}

      {chat.status === 'ready' && chat.cannotSendBecause !== null && (
        <Notice tone="caution" size="sm">
          <span style={{ display: 'block' }}>{chat.cannotSendBecause}</span>
          {chat.cannotSendBecause === NO_AGENT_SENTENCE && settingsTo !== undefined && (
            <span style={{ display: 'block', marginTop: 6 }}>
              <Link to={settingsTo}>Open settings</Link>
            </span>
          )}
        </Notice>
      )}

      {chat.status === 'ready' && (
        <>
          <ChatMessages rows={chat.rows} onStop={() => void chat.stop()} fill={fill} />

          {nothingSaid && starters.length > 1 && (
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
              {starters.slice(1).map((starter) => (
                <PillButton key={starter} size="sm" onClick={() => setDraft(starter)}>
                  {starter}
                </PillButton>
              ))}
            </div>
          )}

          {chat.showingSaved && (
            <p style={{ margin: 0, fontSize: 12, color: 'var(--text-3)' }}>
              Showing what is saved. The reply may still be arriving; close the card and open it
              again to follow it.
            </p>
          )}

          {chat.refusal !== null && (
            <Notice tone="caution" size="sm">
              <span style={{ display: 'block' }}>{chat.refusal}</span>
              <span style={{ display: 'block', marginTop: 8 }}>
                <PillButton size="sm" onClick={chat.dismissRefusal}>
                  dismiss
                </PillButton>
              </span>
            </Notice>
          )}

          {chat.viewing !== null ? (
            <>
              <p style={{ margin: 0, fontSize: 12, color: 'var(--text-3)' }}>
                You are reading an earlier chat. It takes no new messages.
              </p>
              <div>
                <PillButton size="sm" onClick={chat.backToCurrent}>
                  back to the current chat
                </PillButton>
              </div>
            </>
          ) : (
            <>
              <ChatComposer
                value={draft}
                onChange={setDraft}
                onSend={submit}
                sending={chat.sending}
                writing={chat.writing}
                cannotSend={chat.cannotSendBecause !== null}
                announcement={chat.announcement}
              />

              {withHistory && (
                <EarlierChats
                  status={chat.earlier.status}
                  listings={chat.earlier.listings}
                  failure={chat.earlier.failure}
                  onLoad={() => void chat.loadEarlier()}
                  onView={(chatId) => void chat.viewEarlier(chatId)}
                />
              )}
            </>
          )}
        </>
      )}
    </section>
  )
}
