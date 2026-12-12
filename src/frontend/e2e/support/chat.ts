/** Typed answers for the chat addresses, as the stubbed API serves them. */
import type {
  ChatListingView,
  ChatLiveEvent,
  ChatMessageView,
  ChatView,
  CurrentChat,
} from '../../src/api/chats'

const AT = '2026-10-05T12:00:00Z'

export function chatView(over: Partial<ChatView> = {}): ChatView {
  return {
    id: 'chat-1',
    place: { kind: 'card', key: 'acme/shop/101' },
    agent: 'claude',
    model: 'claude-sonnet-5-5',
    startedAt: AT,
    lastUsedAt: AT,
    setAsideAt: null,
    isCurrent: true,
    messages: [],
    ...over,
  }
}

export function personMessage(number: number, text: string): ChatMessageView {
  return {
    number,
    speaker: 'Person',
    text,
    saidAt: AT,
    replyState: null,
    endedAt: null,
    usage: null,
    sizeInDollars: null,
    commands: [],
  }
}

export function replyMessage(number: number, over: Partial<ChatMessageView> = {}): ChatMessageView {
  return {
    number,
    speaker: 'Ai',
    text: '',
    saidAt: AT,
    replyState: 'Answered',
    endedAt: AT,
    usage: null,
    sizeInDollars: null,
    commands: [],
    ...over,
  }
}

export function chatListing(over: Partial<ChatListingView> = {}): ChatListingView {
  return {
    chatId: 'chat-old',
    place: { kind: 'card', key: 'acme/shop/101' },
    agent: 'claude',
    model: 'claude-sonnet-5-5',
    startedAt: AT,
    lastUsedAt: AT,
    isCurrent: false,
    messageCount: 1,
    firstQuestion: 'What does this card say?',
    ...over,
  }
}

export function noChat(over: Partial<CurrentChat> = {}): CurrentChat {
  return {
    chat: null,
    uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
    cannotSendBecause: null,
    ...over,
  }
}

export function liveEvent(over: Partial<ChatLiveEvent> = {}): ChatLiveEvent {
  return {
    sequence: 1,
    at: AT,
    reply: 2,
    kind: 'Began',
    text: null,
    command: null,
    result: null,
    outcome: null,
    ...over,
  }
}

/** The frames a live feed writes, ending with the named end event. */
export const chatStream = (events: ChatLiveEvent[]): string =>
  [...events.map((event) => `data: ${JSON.stringify(event)}\n\n`), 'event: end\ndata: {}\n\n'].join('')
