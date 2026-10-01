/**
 * The kanban board, as the API serves it.
 *
 * These types mirror the C# records in KnowledgeNetwork.Orchestration. They are a projection of
 * a GitHub project board: every card is an issue, pull request or draft item that GitHub already
 * owns.
 */
import { request } from './http'

export interface BoardCard {
  /** The project item's node id — the handle needed to move a card between columns or archive it. */
  itemId: string
  /** Issue or pull request number. Null for draft items that exist only on the project. */
  number: number | null
  title: string
  /** OPEN / CLOSED / MERGED as GitHub reports it. */
  state: string | null
  /** owner/name of the repository this card belongs to. */
  repository: string | null
  url: string | null
  /** The column this card sits in. Null when it is on the project but unplaced. */
  status: string | null
  priority: string | null
  size: string | null
  labels: string[]
  assignees: string[]
}

export interface BoardColumn {
  name: string
  cards: BoardCard[]
}

export interface ProjectBoard {
  projectId: string
  title: string
  /** The project's own page on GitHub. */
  url: string | null
  /** How many items GitHub says the project has archived. */
  archivedCount: number
  /** GitHub's archived-items page for the project, or null when its address is unknown. */
  archivedUrl: string | null
  columns: BoardColumn[]
  fetchedAt: string
}

export interface BoardConfig {
  owner: string
  projectNumber: number
}

export { ApiError as BoardError } from './http'

export const fetchBoard = (signal?: AbortSignal) =>
  request<ProjectBoard>('/api/board', { signal })

export const fetchBoardConfig = (signal?: AbortSignal) =>
  request<BoardConfig>('/api/board/config', { signal })

/**
 * Archives a card, taking it off the board without touching its issue.
 *
 * The server answers with no content: the card is gone from the board, so there is nothing to
 * draw. A refusal comes back as an ordinary {@link ApiError} carrying the server's sentence.
 */
export const archiveCard = (itemId: string, signal?: AbortSignal) =>
  request<void>(`/api/board/items/${encodeURIComponent(itemId)}/archive`, {
    method: 'POST',
    signal,
  })
