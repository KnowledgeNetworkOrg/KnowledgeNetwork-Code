import { useMemo, useRef, useState } from 'react'
import { PillButton } from '../ds/components'
import {
  listChats,
  makeChatCurrent,
  sentenceOf,
  startFreshChat,
  type ChatListingView,
} from '../api/chats'
import { ChatBox } from './chat/ChatBox'
import {
  THREADS_UNREADABLE,
  newThreadRefusal,
  threadRows,
  threadWords,
} from './chatThreads'

/** The board's general chat, its new thread, and the list of earlier threads to carry on in. */
export function GeneralChatPane({
  boardKey,
  onClose,
}: {
  boardKey: string
  onClose: () => void
}) {
  const place = useMemo(() => ({ kind: 'board', key: boardKey }), [boardKey])
  const [epoch, setEpoch] = useState(0)
  const [listOpen, setListOpen] = useState(false)
  const [listState, setListState] = useState<'idle' | 'reading' | 'ready' | 'failed'>('idle')
  const [rows, setRows] = useState<ChatListingView[]>([])
  const [line, setLine] = useState('')
  const [starting, setStarting] = useState(false)
  const readController = useRef<AbortController | null>(null)
  const earlierSpan = useRef<HTMLSpanElement>(null)

  const closeList = () => {
    readController.current?.abort()
    setListOpen(false)
  }

  const readThreads = async (controller: AbortController) => {
    setListState('reading')

    try {
      const threads = await listChats(place, controller.signal)
      if (controller.signal.aborted) return null

      setRows(threadRows(threads))
      setListState('ready')
      setLine((current) => (current === THREADS_UNREADABLE ? '' : current))
      return threads
    } catch {
      if (controller.signal.aborted) return null

      setRows([])
      setListState('failed')
      setLine(THREADS_UNREADABLE)
      return null
    }
  }

  const readList = async () => {
    readController.current?.abort()
    const controller = new AbortController()
    readController.current = controller
    await readThreads(controller)
  }

  const toggleList = () => {
    if (listOpen) {
      closeList()
      return
    }

    setListOpen(true)
    void readList()
  }

  const pick = async (thread: ChatListingView) => {
    if (thread.isCurrent) {
      closeList()
      earlierSpan.current?.querySelector('button')?.focus()
      return
    }

    try {
      await makeChatCurrent(thread.chatId)
      setEpoch((count) => count + 1)
      closeList()
      earlierSpan.current?.querySelector('button')?.focus()
      setLine('')
    } catch (caught) {
      setLine(sentenceOf(caught))
    }
  }

  const startNew = async () => {
    readController.current?.abort()
    const controller = new AbortController()
    setStarting(true)

    try {
      const threads = await readThreads(controller)
      if (threads === null) return

      const refusal = newThreadRefusal(threads)
      if (refusal !== null) {
        setLine(refusal)
        return
      }

      try {
        await startFreshChat(place)
      } catch (caught) {
        setLine(sentenceOf(caught))
        return
      }

      setEpoch((count) => count + 1)
      closeList()
      setLine('')
    } finally {
      setStarting(false)
    }
  }

  const sent = () => {
    if (listOpen) void readList()
  }

  return (
    <aside
      aria-label="General chat"
      onKeyDown={(event) => {
        if (event.key !== 'Escape' || !listOpen) return

        event.preventDefault()
        closeList()
        earlierSpan.current?.querySelector('button')?.focus()
      }}
      style={{
        flex: 'none',
        width: 420,
        maxWidth: '50%',
        minHeight: 0,
        display: 'flex',
        flexDirection: 'column',
        gap: 10,
        padding: 12,
        borderLeft: '1px solid var(--border-rule)',
        background: 'var(--surface-raised)',
      }}
    >
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 8, flexWrap: 'wrap' }}>
        <h2 style={{ margin: 0, fontSize: 14, color: 'var(--text-1)' }}>General chat</h2>
        <span
          style={{
            marginLeft: 'auto',
            display: 'flex',
            alignItems: 'baseline',
            gap: 6,
            flexWrap: 'wrap',
          }}
        >
          <PillButton size="sm" disabled={starting} onClick={() => void startNew()}>
            new thread
          </PillButton>
          <span ref={earlierSpan}>
            <PillButton size="sm" selected={listOpen} onClick={toggleList}>
              earlier threads
            </PillButton>
          </span>
          <PillButton size="sm" onClick={onClose}>
            close
          </PillButton>
        </span>
      </div>

      <p role="status" style={{ margin: 0, fontSize: 12, color: 'var(--text-2)' }}>
        {line}
      </p>

      {listOpen &&
        (listState === 'reading' ? (
          <p style={{ margin: 0, fontSize: 12, color: 'var(--text-3)' }}>reading…</p>
        ) : listState === 'failed' ? null : rows.length === 0 ? (
          <p style={{ margin: 0, fontSize: 12, color: 'var(--text-3)' }}>
            No earlier threads yet.
          </p>
        ) : (
          <ul
            style={{
              listStyle: 'none',
              margin: 0,
              padding: 0,
              display: 'flex',
              flexDirection: 'column',
              gap: 6,
              minHeight: 0,
              maxHeight: '50%',
              overflowY: 'auto',
            }}
          >
            {rows.map((thread) => {
              const words = threadWords(thread)

              return (
                <li key={thread.chatId}>
                  <button
                    type="button"
                    onClick={() => void pick(thread)}
                    style={{
                      display: 'block',
                      width: '100%',
                      textAlign: 'left',
                      padding: '6px 9px',
                      borderRadius: 'var(--radius-md)',
                      border: '1px solid var(--border-rule)',
                      background: 'transparent',
                      color: 'var(--text-1)',
                      fontFamily: 'var(--font-ui)',
                      fontSize: 12,
                      cursor: 'pointer',
                    }}
                  >
                    <span style={{ display: 'block', lineHeight: 1.4 }}>{words.title}</span>
                    <span style={{ display: 'block', fontSize: 11.5, color: 'var(--text-3)' }}>
                      {words.detail}
                      {thread.isCurrent ? ' · current' : ''}
                    </span>
                  </button>
                </li>
              )
            })}
          </ul>
        ))}

      <div style={{ display: 'flex', flex: '1 1 0', flexDirection: 'column', minHeight: 0 }}>
        <ChatBox
          key={epoch}
          place={place}
          settingsTo="/settings?tab=agents"
          withHistory={false}
          fill
          onSent={sent}
        />
      </div>
    </aside>
  )
}
