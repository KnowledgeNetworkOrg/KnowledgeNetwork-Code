import { useEffect, useRef } from 'react'
import { LoadingLine, Notice } from '../../ds/components'
import type { ChatListingView } from '../../api/chats'
import { earlierLine } from './chatWords'

/** The place's set-aside chats, read only when the person opens them. */
export function EarlierChats({
  status,
  listings,
  failure,
  onLoad,
  onView,
}: {
  status: 'idle' | 'loading' | 'ready' | 'failed'
  listings: ChatListingView[]
  failure: string | null
  onLoad: () => void
  onView: (chatId: string) => void
}) {
  const details = useRef<HTMLDetailsElement>(null)

  // A list cleared while its disclosure stayed open (start fresh) is read again, not left blank.
  useEffect(() => {
    if (status === 'idle' && details.current?.open === true) onLoad()
  }, [status, onLoad])

  return (
    <details
      ref={details}
      onToggle={(event) => {
        if (event.currentTarget.open) onLoad()
      }}
    >
      <summary
        style={{
          cursor: 'pointer',
          fontSize: 12,
          color: 'var(--text-3)',
          fontFamily: 'var(--font-ui)',
        }}
      >
        Earlier chats
      </summary>

      <div style={{ display: 'flex', flexDirection: 'column', gap: 6, marginTop: 8 }}>
        {status === 'loading' && <LoadingLine size="sm">Reading earlier chats…</LoadingLine>}

        {status === 'failed' && failure !== null && (
          <Notice tone="danger" size="sm">
            {failure}
          </Notice>
        )}

        {status === 'ready' && listings.length === 0 && (
          <p style={{ margin: 0, fontSize: 12, color: 'var(--text-3)' }}>
            There are no earlier chats here.
          </p>
        )}

        {listings.map((listing) => {
          const line = earlierLine(listing)

          return (
            <button
              key={listing.chatId}
              type="button"
              onClick={() => onView(listing.chatId)}
              style={{
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'flex-start',
                gap: 2,
                padding: '6px 8px',
                borderRadius: 'var(--radius-sm)',
                border: '1px solid var(--border-hair)',
                background: 'var(--surface-raised)',
                color: 'var(--text-1)',
                fontFamily: 'var(--font-ui)',
                fontSize: 12.5,
                textAlign: 'left',
                cursor: 'pointer',
              }}
            >
              <span>{line.title}</span>
              <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{line.detail}</span>
            </button>
          )
        })}
      </div>
    </details>
  )
}
