import type { ChatCommandUse, ChatReplyState, ChatUsage, ChatView } from '../../api/chats'
import type { LiveReply } from './chatLive'

/** One message as the chat draws it: stored, or filled in from the live reply. */
export interface ThreadRow {
  number: number
  speaker: 'Person' | 'Ai'
  text: string
  state: ChatReplyState | null
  commands: ChatCommandUse[]
  usage: ChatUsage | null
  sizeInDollars: number | null
  endedAt: string | null
}

export function threadOf(chat: ChatView | null, live: LiveReply | null): ThreadRow[] {
  if (chat === null) return []

  return chat.messages.map((message) => {
    const beingWritten =
      message.replyState === 'Writing' &&
      live !== null &&
      live.chatId === chat.id &&
      live.reply === message.number

    if (beingWritten && live !== null) {
      return {
        number: message.number,
        speaker: message.speaker,
        text: live.blocks.join('\n\n'),
        state: live.outcome ?? message.replyState,
        commands: live.commands,
        usage: message.usage,
        sizeInDollars: message.sizeInDollars,
        endedAt: message.endedAt,
      }
    }

    return {
      number: message.number,
      speaker: message.speaker,
      text: message.text,
      state: message.replyState,
      commands: message.commands,
      usage: message.usage,
      sizeInDollars: message.sizeInDollars,
      endedAt: message.endedAt,
    }
  })
}

export function writingReplyOf(chat: ChatView | null): number | null {
  const last = chat?.messages.at(-1)

  return last !== undefined && last.replyState === 'Writing' ? last.number : null
}
