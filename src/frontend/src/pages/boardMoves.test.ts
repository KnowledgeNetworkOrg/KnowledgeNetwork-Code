import { afterEach, describe, expect, it, vi } from 'vitest'
import type { BoardCard, ProjectBoard } from '../api/board'
import {
  heldAt,
  placeIn,
  settled,
  shows,
  withMerged,
  withPending,
  type Drag,
  type MoveIntent,
  type PendingMove,
} from './boardMoves'

const card = (itemId: string, over: Partial<BoardCard> = {}): BoardCard => ({
  itemId,
  number: 1,
  title: itemId,
  state: 'OPEN',
  isPullRequest: false,
  repository: 'owner/repo',
  url: null,
  createdAt: '2024-01-01T00:00:00Z',
  updatedAt: '2024-01-01T00:00:00Z',
  closedAt: '2024-01-01T00:00:00Z',
  status: 'Todo',
  priority: null,
  size: null,
  labels: [],
  assignees: [],
  ...over,
})

const board = (columns: Record<string, BoardCard[]>): ProjectBoard => ({
  projectId: 'project',
  title: 'Board',
  owner: 'acme',
  number: 1,
  configured: true,
  settingsRefusal: null,
  url: null,
  archivedCount: 0,
  archivedUrl: null,
  columns: Object.entries(columns).map(([name, cards]) => ({ name, cards })),
  unsetColumnName: 'No Status',
  fetchedAt: '2024-01-01T00:00:00Z',
})

const move = (card: BoardCard, over: Partial<MoveIntent> = {}): MoveIntent => ({
  card,
  fromStatus: 'Todo',
  fromRole: 'backlog',
  toStatus: 'Doing',
  after: null,
  ownDone: false,
  closes: false,
  reopens: false,
  ...over,
})

afterEach(() => vi.unstubAllGlobals())

describe('boardMoves', () => {
  it('withMerged_CardMergedHere_DrawsItClosed', () => {
    const drawn = withMerged(board({ Todo: [card('a'), card('b')] }), ['b'])

    expect(drawn.columns[0].cards.map((one) => one.state)).toEqual(['OPEN', 'CLOSED'])
  })

  it('withPending_CardDroppedAfterAnother_DrawsItAtTheNewPlace', () => {
    const a = card('a')
    const b = card('b')
    const drawn = withPending(board({ Todo: [a], Doing: [b] }), [move(a, { after: 'b', toStatus: 'Doing' })])

    expect(drawn.columns[0].cards).toEqual([])
    expect(drawn.columns[1].cards.map((one) => one.itemId)).toEqual(['b', 'a'])
    expect(drawn.columns[1].cards[1].status).toBe('Doing')
  })

  it('placeIn_CardDroppedAfterOneThatHasLeft_FallsBackToTheReadPlace', () => {
    const a = card('a')
    const read = [card('x'), a, card('y')]
    const others = [card('x'), card('y')]

    expect(placeIn(read, others, move(a, { after: 'gone' }))).toBe(1)
  })

  it('shows_CardReadInTheColumnItWasDroppedTo_IsTrue', () => {
    const a = card('a')

    expect(shows(board({ Doing: [card('x'), a] }), move(a, { after: 'x' }))).toBe(true)
  })

  it('shows_CardReadAfterAnotherCardThanTheOneItWasDroppedAfter_IsFalse', () => {
    const a = card('a')

    expect(shows(board({ Doing: [card('x'), card('y'), a] }), move(a, { after: 'x' }))).toBe(false)
  })

  it('settled_SavedMoveTheReadDoesNotShowYet_KeepsItForOneMoreRead', () => {
    const a = card('a')
    const pending: PendingMove[] = [{ intent: move(a), saved: true, reads: 0 }]

    expect(settled(pending, board({ Todo: [a], Doing: [card('x')] }))).toEqual([
      { intent: move(a), saved: true, reads: 1 },
    ])
  })

  it('heldAt_KeyboardDragPastTheWindowBottom_DrawsItAboveItsGap', () => {
    vi.stubGlobal('window', { innerHeight: 800 })
    const drag: Drag = {
      card: card('a'),
      fromAfter: null,
      height: 60,
      width: 100,
      x: 0,
      y: 0,
      keyboard: true,
      over: { column: 0, index: 0, top: 780, left: 50, width: 200, after: null },
    }

    expect(heldAt(drag)).toEqual({ left: 100, top: 712 })
  })
})
