import { useState } from 'react'
import { PillButton } from '../ds/components'
import type { Run } from '../api/runs'
import { ChatBox } from './chat/ChatBox'
import { cardPlaceOf, startersOf } from './cardChatParts'
import { readChatBoxHidden, writeChatBoxHidden } from './chatBoxPreference'

/** The card's own chat, shown at the foot of its popup and remembered per computer. */
export function CardChat({
  repository,
  number,
  title,
  run,
  onSent,
}: {
  repository: string
  number: number
  title: string
  run: Run | null
  onSent: (key: string) => void
}) {
  const [hidden, setHidden] = useState(() => {
    try {
      return readChatBoxHidden(window.localStorage)
    } catch {
      return false
    }
  })

  const place = cardPlaceOf(repository, number)

  const hide = () => {
    setHidden(true)
    try {
      writeChatBoxHidden(window.localStorage, true)
    } catch {
      // The choice still holds for this card; only the memory of it is refused.
    }
  }

  const show = () => {
    setHidden(false)
    try {
      writeChatBoxHidden(window.localStorage, false)
    } catch {
      // The choice still holds for this card; only the memory of it is refused.
    }
  }

  return (
    <section aria-label="Chat about this card">
      {hidden ? (
        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <span style={{ fontSize: 12, color: 'var(--text-3)' }}>Chat about this card</span>
          <PillButton size="sm" tone="ghost" onClick={show}>
            show chat
          </PillButton>
        </div>
      ) : (
        <ChatBox
          place={place}
          heading="Ask about this card"
          starters={startersOf(run)}
          title={title}
          settingsTo="/settings?tab=agents"
          onSent={() => onSent(place.key)}
          onHide={hide}
        />
      )}
    </section>
  )
}
