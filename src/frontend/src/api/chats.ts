/**
 * The chats this computer holds, as the API serves them.
 *
 * A place is a kind and a key, so these calls serve a card's chat and a board's general chat
 * without knowing which is which.
 */
import { ApiError, postJson, reasonOf, request } from './http'

export type ChatReplyState = 'Writing' | 'Answered' | 'Failed' | 'Stopped' | 'NeverAnswered'

export type ChatReplyOutcome = 'Answered' | 'Failed' | 'Stopped'

export interface ChatPlaceRef {
  kind: string
  key: string
}

export interface ChatUsage {
  inputTokens: number | null
  outputTokens: number | null
  cacheReadTokens: number | null
  cacheWriteTokens: number | null
  reasoningTokens: number | null
  modelTime: string | null
}

export interface ChatCommandUse {
  command: string
  result: 'Answered' | 'Refused'
}

export interface ChatMessageView {
  number: number
  speaker: 'Person' | 'Ai'
  text: string
  saidAt: string
  replyState: ChatReplyState | null
  endedAt: string | null
  usage: ChatUsage | null
  sizeInDollars: number | null
  commands: ChatCommandUse[]
}

export interface ChatView {
  id: string
  place: ChatPlaceRef
  agent: string
  model: string
  startedAt: string
  lastUsedAt: string
  setAsideAt: string | null
  isCurrent: boolean
  messages: ChatMessageView[]
}

export interface ChatUses {
  agent: string
  model: string
  /** Absent from a server from before the effort level, so the box draws no level. */
  effort?: string | null
}

export interface CurrentChat {
  chat: ChatView | null
  uses: ChatUses | null
  cannotSendBecause: string | null
}

export interface ChatListingView {
  chatId: string
  place: ChatPlaceRef
  agent: string
  model: string
  startedAt: string
  lastUsedAt: string
  isCurrent: boolean
  messageCount: number
  firstQuestion: string | null
}

export interface ChatSent {
  chatId: string
  personMessage: number
  reply: number
}

export interface ChatPlacesView {
  kind: string
  keys: string[]
}

export interface ChatLiveEvent {
  sequence: number
  at: string
  reply: number
  kind: 'Began' | 'Said' | 'CommandCalled' | 'Ended'
  text: string | null
  command: string | null
  result: 'Answered' | 'Refused' | null
  outcome: ChatReplyOutcome | null
}

const placeQuery = (place: ChatPlaceRef) =>
  new URLSearchParams({ kind: place.kind, key: place.key }).toString()

/** The place's current chat, what a new one would use, and why nothing can be sent. */
export const readCurrentChat = (place: ChatPlaceRef, signal?: AbortSignal) =>
  request<CurrentChat>(`/api/chats/current?${placeQuery(place)}`, { signal })

/** The place's chats, most recent first. */
export const listChats = (place: ChatPlaceRef, signal?: AbortSignal) =>
  request<ChatListingView[]>(`/api/chats?${placeQuery(place)}`, { signal })

/** One chat, current or set aside, whole. */
export const readChat = (id: string, signal?: AbortSignal) =>
  request<ChatView>(`/api/chats/${encodeURIComponent(id)}`, { signal })

/** Stores the person's words and starts the reply that answers them. */
export const sendChatMessage = (
  place: ChatPlaceRef,
  message: string,
  title: string | null,
  signal?: AbortSignal,
) =>
  postJson<ChatSent>(
    '/api/chats/send',
    { kind: place.kind, key: place.key, message, ...(title === null ? {} : { title }) },
    signal,
  )

/** Stops the chat's running reply, if it has one. */
export const stopChat = (id: string, signal?: AbortSignal) =>
  request<void>(`/api/chats/${encodeURIComponent(id)}/stop`, { method: 'POST', signal })

/** Makes a set-aside chat of a board its place's current chat again. */
export const makeChatCurrent = (id: string, signal?: AbortSignal) =>
  request<void>(`/api/chats/${encodeURIComponent(id)}/make-current`, { method: 'POST', signal })

/** Starts a new chat at the place, setting the current one aside. */
export const startFreshChat = (place: ChatPlaceRef, signal?: AbortSignal) =>
  postJson<ChatView>('/api/chats/start-fresh', { kind: place.kind, key: place.key }, signal)

/** The keys of this computer's places of one kind that hold a chat. */
export const readChatPlaces = (kind: string, signal?: AbortSignal) =>
  request<ChatPlacesView>(`/api/chats/places?${new URLSearchParams({ kind }).toString()}`, { signal })

/**
 * Opens a live connection to a chat's running reply and calls back with each event.
 *
 * The API ends the stream with a named "end" event; that is the caller's signal to stop
 * listening, or EventSource would reconnect to a finished turn forever.
 */
export function watchChatEvents(
  id: string,
  onEvent: (event: ChatLiveEvent) => void,
  onEnd: () => void,
): EventSource {
  const source = new EventSource(`/api/chats/${encodeURIComponent(id)}/events`)

  source.onmessage = (message) => {
    onEvent(JSON.parse(message.data) as ChatLiveEvent)
  }

  source.addEventListener('end', () => {
    source.close()
    onEnd()
  })

  return source
}

/** The server's own sentence for a refusal, or a plain cause when it wrote none. */
export function sentenceOf(caught: unknown): string {
  if (caught instanceof ApiError && caught.written) return caught.message

  return reasonOf(caught)
}
