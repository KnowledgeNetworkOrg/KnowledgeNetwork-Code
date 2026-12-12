import { MessageSquare } from 'lucide-react'
import {
  CARD_RELATION,
  CardFilterProp,
  CardRunOf,
  FilterCard,
  GrownCard,
  IssueCard,
  type BoardFilter,
} from '../../ds/components'
import type { BoardCard } from '../../api/board'
import { canCancel, cancelWaitsOffline, canResume, type RemoteRun, type Run } from '../../api/runs'
import { ArchiveButton } from '../ArchiveButton'
import { RunPanelCard, RunStartNote } from './RunPanelCard'
import {
  cardRemoteRun,
  cardRun,
  cardRuns,
  doneOf,
  hasIssue,
  isClosed,
  remoteRunOf,
  type CardActions,
} from './cardParts'

/** A card on the board: its face, or grown in the same place, or the Run panel in place of that. */
export function ColumnCard({
  card,
  project,
  configured,
  settingsRefusal,
  column,
  index,
  runs,
  remoteRuns,
  filter,
  isGrown,
  isChoosing,
  isWaiting,
  isSaving,
  offline,
  repoLabels,
  tabIndex,
  stillCancelling,
  hasChat,
  actions,
}: {
  card: BoardCard
  /** The shown project, whose item ids the card carries. */
  project?: string | null
  /** The shown board is a listed board, so its cards offer a run. */
  configured: boolean
  /** The missing-branch sentence when this board's project has lost its picked branch, else null. */
  settingsRefusal?: string | null
  column: number
  index: number
  runs: Run[]
  /** The runs other computers hold, drawn only when this card has no local run. */
  remoteRuns: RemoteRun[]
  filter: BoardFilter
  isGrown: boolean
  isChoosing: boolean
  isWaiting: boolean
  isSaving: boolean
  offline: boolean
  /** Each repository's label for the GitHub link, or none on a board of one repository. */
  repoLabels: Record<string, string>
  tabIndex: number
  /** The runs whose cancel is still finishing in the background, by id: their Cancel stays disabled. */
  stillCancelling: string[]
  /** Whether this card's place holds a chat, drawn as a small mark on its face. */
  hasChat: boolean
  actions: CardActions
}) {
  const closed = isClosed(card)
  const run = CardRunOf(card, runs)
  // A local run wins in every state, even when another computer's is newer.
  const remote = run === null ? remoteRunOf(card, remoteRuns) : null
  const drawn = run !== null ? cardRun(run) : remote !== null ? cardRemoteRun(remote) : undefined
  const faceFilter = CardFilterProp(FilterCard(card, run), filter)

  // "Cancel run" is wired only where the server would accept it. Publishing is short, and half of it
  // is worse. A paused run, or one at a gate, has no agent going, and cancelling it closes its
  // draft on GitHub, so offline it waits; this pill's disabled state is the still-cancelling mark.
  const canCancelRun = run !== null && canCancel(run) && !(offline && cancelWaitsOffline(run))
  const stopping = run !== null && stillCancelling.includes(run.id)

  if (!isGrown) {
    return (
      <div
        data-face={card.itemId}
        data-card={card.itemId}
        data-slot={card.itemId}
        onPointerDown={(event) => actions.pick(card, column, index, event)}
        style={{ position: 'relative' }}
      >
        <IssueCard
          onOpen={hasIssue(card) ? () => actions.open(card.itemId) : undefined}
          number={card.number}
          repository={card.repository !== null ? repoLabels[card.repository] : undefined}
          title={card.title}
          priority={card.priority ?? undefined}
          size={card.size ?? undefined}
          done={closed}
          run={drawn}
          filter={faceFilter}
          saving={isSaving}
          tabIndex={tabIndex}
          onClick={hasIssue(card) ? () => actions.grow(card.itemId) : undefined}
        />
        {hasChat && (
          <span
            role="img"
            aria-label="This card has a chat"
            title="This card has a chat"
            style={{
              position: 'absolute',
              top: 10,
              right: 11,
              pointerEvents: 'none',
              color: 'var(--text-3)',
              display: 'flex',
              opacity:
                faceFilter !== undefined && !faceFilter.hit ? CARD_RELATION.unrelatedOpacity : 1,
            }}
          >
            <MessageSquare size={13} aria-hidden />
          </span>
        )}
      </div>
    )
  }

  return (
    <div
      data-open={card.itemId}
      data-grown=""
      data-slot={card.itemId}
      tabIndex={tabIndex}
      className="flex flex-col gap-2 rounded-xl outline-none focus-visible:outline-2 focus-visible:outline-solid focus-visible:outline-offset-2 focus-visible:outline-ink-accent"
    >
      {/* Off the listed boards the grown card is drawn instead, with its note in place of ▶ run. */}
      {isChoosing && configured ? (
        <RunPanelCard
          card={card}
          runs={cardRuns(card, runs)}
          isWaiting={isWaiting}
          offline={offline}
          onCancel={actions.cancelChoosing}
          onStart={(choice) => actions.hold(card, choice)}
        />
      ) : (
        <>
          <GrownCard
            number={card.number}
            title={card.title}
            priority={card.priority ?? undefined}
            size={card.size ?? undefined}
            labels={card.labels}
            assignees={card.assignees}
            run={drawn && { ...drawn, now: drawn.line ? { title: drawn.line } : undefined }}
            done={closed ? doneOf(card) : undefined}
            issueUrl={card.url ?? undefined}
            repository={card.repository !== null ? repoLabels[card.repository] : undefined}
            onOpen={() => actions.open(card.itemId)}
            onShrink={() => actions.shrink(card.itemId)}
            // GrownCard's ▶ run has no disabled state, so offline it is left out.
            onRun={offline || !configured ? undefined : actions.choose}
            onCancel={canCancelRun && run ? () => void actions.cancel(run) : undefined}
            cancelDisabled={stopping}
            onResume={run && canResume(run) ? () => void actions.resume(run) : undefined}
            // A merge pill has no offline-disabled state, so offline it is left out like ▶ run.
            onMerge={
              !offline && run && run.state === 'Finished' && run.pullRequestNumber !== null
                ? () => actions.merge(card, run)
                : undefined
            }
          />

          {!closed && !configured && run === null && (
            <RunStartNote settingsRefusal={settingsRefusal} />
          )}

          {closed && (
            <div className="flex justify-end gap-2">
              <ArchiveButton
                card={card}
                project={project}
                offline={offline}
                saving={isSaving}
                onArchiving={actions.archiving}
                onArchived={actions.archived}
                onFailed={(caught) => actions.fail('Could not archive the card', caught)}
              />
            </div>
          )}
        </>
      )}
    </div>
  )
}
