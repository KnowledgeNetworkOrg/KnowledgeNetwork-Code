import { Play } from 'lucide-react'
import { CARD_DROP_REASONS } from '../../ds/components'

const RUN_BUTTON_CLASS =
  'flex shrink-0 items-center gap-1.5 rounded px-2 py-1 text-xs font-medium text-ink-2 transition-colors hover:bg-hover hover:text-ink-1 disabled:cursor-not-allowed disabled:text-ink-3 disabled:hover:bg-transparent'

/**
 * Cancel and Start. On a card that already has a run, Start says Run again, so the click that
 * starts a competing run never reads the same as the one that starts a first run.
 */
export function PanelButtons({
  canStart,
  isAgain,
  offline,
  onCancel,
  onStart,
}: {
  canStart: boolean
  isAgain: boolean
  offline: boolean
  onCancel: () => void
  onStart: () => void
}) {
  return (
    <div className="mt-2 flex items-center justify-end gap-2">
      <button type="button" onClick={onCancel} className={RUN_BUTTON_CLASS}>
        Cancel
      </button>
      <button
        type="button"
        onClick={onStart}
        disabled={!canStart || offline}
        title={offline ? CARD_DROP_REASONS.offline : undefined}
        className={RUN_BUTTON_CLASS}
      >
        <Play size={12} />
        {isAgain ? 'Run again' : 'Start'}
      </button>
    </div>
  )
}
