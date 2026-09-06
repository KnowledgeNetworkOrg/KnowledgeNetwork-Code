/**
 * The kanban board, as the API serves it.
 *
 * These types mirror the C# records in KnowledgeNetwork.Orchestration. They are a projection of
 * a GitHub project board: every card is an issue, pull request or draft item that GitHub already
 * owns, so nothing here is local state that could drift.
 */

export interface BoardCard {
  /** The project item's node id — the handle needed to move a card between columns. */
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
  columns: BoardColumn[]
  fetchedAt: string
}

export interface BoardConfig {
  owner: string
  projectNumber: number
}

/** Thrown with the server's own message, so failures stay readable rather than becoming "failed to fetch". */
export class BoardError extends Error {}

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  let response: Response

  try {
    response = await fetch(path, { signal })
  } catch {
    throw new BoardError('Could not reach the API. Is it running on port 5000?')
  }

  if (!response.ok) {
    // The API reports upstream problems as { error: "..." }; fall back to the status line.
    const body = await response.json().catch(() => null)
    const message =
      body && typeof body === 'object' && 'error' in body
        ? String((body as { error: unknown }).error)
        : `${response.status} ${response.statusText}`

    throw new BoardError(message)
  }

  return (await response.json()) as T
}

export const fetchBoard = (signal?: AbortSignal) =>
  getJson<ProjectBoard>('/api/board', signal)

export const fetchBoardConfig = (signal?: AbortSignal) =>
  getJson<BoardConfig>('/api/board/config', signal)
