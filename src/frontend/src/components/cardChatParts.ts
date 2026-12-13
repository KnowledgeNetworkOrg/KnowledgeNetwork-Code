import type { ChatPlaceRef } from '../api/chats'
import type { Run } from '../api/runs'
import { CardRunState } from '../ds/components'

/** The place a card's chat belongs to, as the backend spells it. */
export const cardPlaceOf = (repository: string, number: number): ChatPlaceRef => ({
  kind: 'card',
  key: `${repository}/${number}`.toLowerCase(),
})

const WAITING = ['Why is this run waiting?', 'How is this run going?', 'What does this card say?']
const REVIEWED = ['What did the reviewers find?', 'How is this run going?', 'What does this card say?']
const GOING = ['How is this run going?', 'What does this card say?']
const ALONE = ['What does this card say?']

/** The questions a card offers, best first, from the run the page already holds. */
export function startersOf(run: Run | null): string[] {
  if (run === null) return ALONE

  const state = CardRunState(run)
  if (state === 'asks' || state === 'paused' || run.state === 'Queued') return WAITING

  const reviewed = run.steps.some((step) => step.kind === 'Review' && step.reviewVerdict !== null)

  return reviewed ? REVIEWED : GOING
}

/** On a wide window the remembered choice decides; on a narrow one only a press in this opening does. */
export const chatPaneShown = (wide: boolean, hidden: boolean, asked: boolean): boolean =>
  wide ? !hidden : asked

/** Whether a board card's key is one of the keys that hold a chat. */
export const hasChatMark = (
  keys: ReadonlySet<string>,
  repository: string | null,
  number: number | null,
): boolean =>
  repository !== null && number !== null && keys.has(cardPlaceOf(repository, number).key)
