import { CardNumber, SaveFailedNotice, UndoNotice } from '../ds/components'
import { WRITER, type HeldStarts } from '../hooks/useHeldStart'

/**
 * The undo notice after ▶ run, and in its place the refusal if the server turns the start down.
 *
 * Drawn by the shell, outside the sliding pair, so it floats over whichever page is showing and
 * its clock runs out whether or not the board is still on screen.
 */
export function HeldStartNotice({ starts }: { starts: HeldStarts }) {
  const { held, refused } = starts
  if (held === null && refused === null) return null

  return (
    <div
      style={{
        position: 'fixed',
        bottom: 24,
        left: 0,
        right: 0,
        margin: '0 auto',
        width: 'fit-content',
        zIndex: 50,
        display: 'flex',
        flexDirection: 'column',
        gap: 8,
      }}
    >
      {refused && (
        <SaveFailedNotice reason={refused.message} onRetry={starts.retry} onDismiss={starts.dismiss}>
          Could not start <CardNumber number={refused.start.card.number} />.
        </SaveFailedNotice>
      )}

      {held && (
        <UndoNotice
          key={held.id}
          onUndo={() => starts.undo(held.id)}
          onExpire={() => starts.release(held.id)}
        >
          Started <CardNumber number={held.card.number} /> with {held.choice?.writing.agent ?? WRITER}.
        </UndoNotice>
      )}
    </div>
  )
}
