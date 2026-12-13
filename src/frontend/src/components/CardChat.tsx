import type { Run } from '../api/runs'
import { ChatBox } from './chat/ChatBox'
import { cardPlaceOf, startersOf } from './cardChatParts'

/** The card's own chat, as the pane down its popup's right side. */
export function CardChat({
  repository,
  number,
  title,
  run,
  onSent,
  onHide,
}: {
  repository: string
  number: number
  title: string
  run: Run | null
  onSent: (key: string) => void
  onHide: () => void
}) {
  const place = cardPlaceOf(repository, number)

  // 400 keeps the message list room in a short popup: the pane scrolls instead of squeezing it.
  return (
    <div style={{ display: 'flex', flex: '1 1 0', flexDirection: 'column', minHeight: 400 }}>
      <ChatBox
        place={place}
        heading="Ask about this card"
        starters={startersOf(run)}
        title={title}
        settingsTo="/settings?tab=agents"
        onSent={() => onSent(place.key)}
        onHide={onHide}
        fill
      />
    </div>
  )
}
