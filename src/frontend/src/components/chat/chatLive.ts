import type { ChatCommandUse, ChatLiveEvent, ChatReplyOutcome, ChatView } from '../../api/chats'

/** A reply being written, as the feed has told it so far. */
export interface LiveReply {
  chatId: string
  reply: number
  blocks: string[]
  commands: ChatCommandUse[]
  lastSequence: number
  outcome: ChatReplyOutcome | null
}

/** How many times one feed's end may be followed again before the saved chat is shown as it is. */
export const MAX_REOPENS = 3

export const beginLive = (chatId: string, reply: number): LiveReply => ({
  chatId,
  reply,
  blocks: [],
  commands: [],
  lastSequence: 0,
  outcome: null,
})

export function applyLiveEvent(live: LiveReply, event: ChatLiveEvent): LiveReply {
  if (event.reply !== live.reply || event.sequence <= live.lastSequence) return live

  const next: LiveReply = { ...live, lastSequence: event.sequence }

  switch (event.kind.toLowerCase()) {
    case 'said':
      if (event.text !== null && event.text.trim() !== '') {
        next.blocks = [...live.blocks, event.text]
      }
      break
    case 'commandcalled':
      if (event.command !== null && event.result !== null) {
        next.commands = [...live.commands, { command: event.command, result: event.result }]
      }
      break
    case 'ended':
      next.outcome = event.outcome
      break
  }

  return next
}

export function afterFeedEnd(
  chat: ChatView | null,
  reopened: number,
): 'follow-again' | 'give-up' | 'stop' {
  const last = chat?.messages.at(-1)

  if (last === undefined || last.replyState !== 'Writing') return 'stop'

  return reopened < MAX_REOPENS ? 'follow-again' : 'give-up'
}
