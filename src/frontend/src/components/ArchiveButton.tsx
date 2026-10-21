import { useState } from 'react'
import { CARD_DROP_REASONS, PillButton } from '../ds/components'
import { archiveCard, type BoardCard } from '../api/board'

/** Said on a button held back while the card's move saves. */
export const SAVING_TITLE = 'Its move is still saving.'

/**
 * Takes a card off the board, from a grown card or the popup. There is no confirmation step:
 * GitHub undoes an archive in one click.
 */
export function ArchiveButton({
  card,
  project,
  offline = false,
  saving = false,
  onArchiving,
  onArchived,
  onFailed,
}: {
  card: BoardCard
  /** The shown project, whose item ids the card carries. */
  project?: string | null
  /** GitHub can't be reached, so the write is refused at the source. */
  offline?: boolean
  /** The card's move is still on its way: an archive now would race it. */
  saving?: boolean
  onArchiving: () => void
  onArchived: (itemId: string) => Promise<void>
  onFailed: (caught: unknown) => void
}) {
  const [isArchiving, setIsArchiving] = useState(false)

  const archive = async () => {
    setIsArchiving(true)
    onArchiving()

    try {
      await archiveCard(card.itemId, project)
      await onArchived(card.itemId)
    } catch (caught) {
      onFailed(caught)
    } finally {
      setIsArchiving(false)
    }
  }

  return (
    <PillButton
      tone="quiet"
      disabled={isArchiving || offline || saving}
      title={
        offline
          ? CARD_DROP_REASONS.offline
          : saving
            ? SAVING_TITLE
            : "Take this card off the board. GitHub keeps it, and it can be restored from the project's archived items."
      }
      onClick={() => void archive()}
    >
      archive
    </PillButton>
  )
}
