/**
 * The kanban board, as the API serves it.
 *
 * These types mirror the C# records in KnowledgeNetworkCode.Orchestration. They are a projection of
 * a GitHub project board: every card is an issue, pull request or draft item that GitHub already
 * owns.
 */
import { postJson, request } from './http'

export interface BoardLabel {
  name: string
  /** GitHub's six-digit hex, no '#'. */
  color: string | null
}

export interface BoardCard {
  /** The project item's node id — the handle needed to move a card between columns or archive it. */
  itemId: string
  /** Issue or pull request number. Null for draft items that exist only on the project. */
  number: number | null
  title: string
  /** The login that owns the board this card sits on. */
  boardOwner?: string | null
  /** The board's number, beside `boardOwner`. */
  boardNumber?: number | null
  /** OPEN / CLOSED / MERGED as GitHub reports it. */
  state: string | null
  /** When GitHub closed the issue or pull request, its own ISO 8601 moment. Null while open. */
  closedAt: string | null
  /** A pull request rather than an issue: only an issue is closed or reopened by a card move. */
  isPullRequest: boolean
  /** owner/name of the repository this card belongs to. */
  repository: string | null
  url: string | null
  /** When GitHub made it, its own ISO 8601 moment. Null for content the token cannot read. */
  createdAt: string | null
  /** When GitHub last updated it, its own ISO 8601 moment. Null for content the token cannot read. */
  updatedAt: string | null
  /** The column this card sits in. Null when it is on the project but unplaced. */
  status: string | null
  priority: string | null
  size: string | null
  labels: BoardLabel[]
  assignees: string[]
}

export interface BoardColumn {
  name: string
  cards: BoardCard[]
}

export interface ProjectBoard {
  projectId: string
  title: string
  /** The login that owns this board, so the header can find its project's profile. */
  owner: string | null
  /** The board's number, beside `owner`. */
  number: number | null
  /** True when this is a listed board, where a run can keep its card up to date. */
  configured: boolean
  /** The missing-branch sentence when this board's project has lost its picked branch, else null. */
  settingsRefusal: string | null
  /** The project's own page on GitHub. */
  url: string | null
  /** How many items GitHub says the project has archived. */
  archivedCount: number
  /** GitHub's archived-items page for the project, or null when its address is unknown. */
  archivedUrl: string | null
  columns: BoardColumn[]
  /**
   * The column of cards with no Status: "No Status", unless a Status option has that name. A move to
   * it clears the card's Status.
   */
  unsetColumnName: string
  fetchedAt: string
}

export interface BoardConfig {
  owner: string
  projectNumber: number
}

/** One project board the app can show, in the header menu's shape. */
export interface ProjectSummary {
  /** The project's node id. */
  id: string
  title: string
  /** The login that owns it, the menu's group. */
  owner: string | null
  /** Its number under that owner, which with the owner is how settings name a board. */
  number: number | null
  /** Its first view's layout, lower-cased: board, table or roadmap. */
  layout: string | null
  /** The first repository linked to it, when GitHub names one. */
  repository: string | null
  /** How many of its items are open. */
  open: number
}

export { ApiError as BoardError } from './http'

const withProject = (path: string, project?: string | null) =>
  project ? `${path}?project=${encodeURIComponent(project)}` : path

export const fetchBoard = (project?: string | null, signal?: AbortSignal) =>
  request<ProjectBoard>(withProject('/api/board', project), { signal })

/** Every project the app can show: each listed owner's and the viewer's. */
export const fetchProjects = (signal?: AbortSignal) =>
  request<ProjectSummary[]>('/api/board/projects', { signal })

/**
 * One archived item on the project, read on the board filter's first words. Only issues and pull
 * requests are served, so a number and a link are always present.
 */
export interface ArchivedItem {
  number: number
  title: string
  url: string
  repository: string | null
  /** OPEN / CLOSED / MERGED as GitHub reports it, so the done search keeps the closed ones. */
  state: string | null
}

/**
 * The project's archived items, asked for only once the board filter has words: the board carries
 * their count but never their details.
 */
export const fetchArchivedItems = (project?: string | null, signal?: AbortSignal) =>
  request<ArchivedItem[]>(withProject('/api/board/archived', project), { signal })

export const fetchBoardConfig = (signal?: AbortSignal) =>
  request<BoardConfig>('/api/board/config', { signal })

/** One comment on an issue, as GitHub returns it: the node's id, the author's login (null for a
 *  deleted account), its `createdAt` as an ISO moment, unworded, and the unrendered markdown. */
export interface IssueCardComment {
  id: string
  by: string | null
  at: string
  body: string
}

/** One card's issue: its text as GitHub stores it, unrendered markdown, and what GitHub says about it. */
export interface IssueCardDetail {
  body: string
  /** A login, or "" when GitHub names no one. */
  author: string
  createdAt: string
  /** GitHub's totalCount, which may exceed `comments.length` when the thread is long. */
  commentCount: number
  /** The newest comments, oldest first as GitHub orders them. */
  comments: IssueCardComment[]
}

/**
 * A card's issue, text and facts, asked for when its card is opened because the board carries no
 * bodies. A refusal is an {@link ApiError} carrying the server's sentence.
 */
export const fetchIssueCard = async (repository: string, number: number, signal?: AbortSignal) => {
  const [owner, name] = repository.split('/')

  return request<IssueCardDetail>(
    `/api/board/issues/${encodeURIComponent(owner)}/${encodeURIComponent(name)}/${number}`,
    { signal },
  )
}

/**
 * Archives a card, taking it off the board without touching its issue.
 *
 * The server answers with no content: the card is gone from the board, so there is nothing to
 * draw. A refusal comes back as an ordinary {@link ApiError} carrying the server's sentence.
 */
export const archiveCard = (itemId: string, project?: string | null, signal?: AbortSignal) =>
  postJson<void>(withProject('/api/board/archive', project), { itemId }, signal)

/**
 * Moves a card to a column, and to a place in it, because a person dropped it there.
 *
 * `status` null keeps the card in its column and only reorders it; `after` is the item the card
 * lands behind, or null for the top. The server answers with no content: the board is read again to
 * draw it. A refusal comes back as an ordinary {@link ApiError} carrying the server's sentence.
 */
export const moveCard = (
  itemId: string,
  status: string | null,
  after: string | null,
  project?: string | null,
  signal?: AbortSignal,
) =>
  postJson<void>(
    withProject(`/api/board/items/${encodeURIComponent(itemId)}/move`, project),
    { status, after },
    signal,
  )

/**
 * Closes a card's issue as completed, when it is dropped into Done. The server finds the issue from
 * the card itself and refuses anything that is not an issue on this board.
 * The card goes in a JSON body, here and in reopen and archive, for the reason the server's
 * `BoardItemRequest` gives.
 */
export const closeIssue = (itemId: string, project?: string | null, signal?: AbortSignal) =>
  postJson<void>(withProject('/api/board/close', project), { itemId }, signal)

/** Reopens a card's issue, when it is taken back out of Done or reopened from its popup. */
export const reopenIssue = (itemId: string, project?: string | null, signal?: AbortSignal) =>
  postJson<void>(withProject('/api/board/reopen', project), { itemId }, signal)
