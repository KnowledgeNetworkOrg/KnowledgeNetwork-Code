import type { ChatListingView } from '../api/chats'
import { ago } from './howLongAgo'

export const NO_THREAD_YET = 'There is no thread yet. Send a message to begin one.'
export const THREAD_IS_EMPTY =
  'This thread has no message yet, so there is nothing to start over from.'
export const THREADS_UNREADABLE = 'The earlier threads could not be read.'

/** The board's place key, or null when it cannot name one. */
export function boardChatKey(owner: string | null, number: number | null): string | null {
  if (owner === null || number === null) return null

  const trimmed = owner.trim()
  if (trimmed === '' || /[\s/]/.test(trimmed)) return null
  if (!Number.isInteger(number) || number < 1) return null

  return `${trimmed.toLowerCase()}/${number}`
}

/** The threads worth listing, in the order the tool gave them. */
export const threadRows = (threads: ChatListingView[]): ChatListingView[] =>
  threads.filter((thread) => thread.isCurrent || thread.messageCount > 0)

/** A thread's one-line first question, and when it was last used with its message count. */
export function threadWords(thread: ChatListingView): { title: string; detail: string } {
  const question = (thread.firstQuestion ?? '').replace(/\s+/g, ' ').trim()
  const count = thread.messageCount

  return {
    title: question === '' ? 'No message yet' : question,
    detail: `${ago(thread.lastUsedAt)} · ${count} ${count === 1 ? 'message' : 'messages'}`,
  }
}

/** Why a new thread cannot start, or null when the current one has a message. */
export function newThreadRefusal(threads: ChatListingView[]): string | null {
  const current = threads.find((thread) => thread.isCurrent)
  if (current === undefined) return NO_THREAD_YET
  if (current.messageCount === 0) return THREAD_IS_EMPTY

  return null
}
