import { useState } from 'react'
import { PillButton } from '../ds/components'
import { archiveCard, type BoardCard } from '../api/board'

/**
 * Takes a card off the board, from a grown card or the popup. There is no confirmation step:
 * GitHub undoes an archive in one click.
 */
export function ArchiveButton({
  card,
  onArchiving,
  onArchived,
  onFailed,
}: {
  card: BoardCard
  onArchiving: () => void
  onArchived: (itemId: string) => Promise<void>
  onFailed: (caught: unknown) => void
}) {
  const [isArchiving, setIsArchiving] = useState(false)

  const archive = async () => {
    setIsArchiving(true)
    onArchiving()

    try {
      await archiveCard(card.itemId)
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
      disabled={isArchiving}
      title="Take this card off the board. GitHub keeps it, and it can be restored from the project's archived items."
      onClick={() => void archive()}
    >
      archive
    </PillButton>
  )
}
