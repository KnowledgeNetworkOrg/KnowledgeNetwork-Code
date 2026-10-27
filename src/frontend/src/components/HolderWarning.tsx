import { WarningDialog } from '../ds/components'

const holderNames = (holders: string[]) =>
  holders.length > 3
    ? `${holders.slice(0, 3).join(', ')} and ${holders.length - 3} more`
    : holders.join(', ')

/**
 * The question before a run is started on a card somebody else already holds. Starting only adds
 * the person beside them; the holder's claim stays.
 */
export function HolderWarning({
  number,
  holders,
  onStart,
  onLeave,
}: {
  number: number
  holders: string[]
  onStart: () => void
  onLeave: () => void
}) {
  return (
    <WarningDialog
      title={`#${number} is already held by ${holderNames(holders)}`}
      body="Starting a run adds you beside them. Their claim stays."
      cancelLabel="Leave it"
      onCancel={onLeave}
      actions={[{ label: 'Start anyway', tone: 'primary', default: true, onSelect: onStart }]}
    />
  )
}
