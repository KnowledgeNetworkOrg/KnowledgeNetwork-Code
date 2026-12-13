import type { ChatCommandUse, ChatListingView, ChatReplyState, ChatUsage, ChatUses } from '../../api/chats'
import { chatTakesEffort } from '../../api/chatEffort'
import { ago } from '../howLongAgo'
import { dollarsWords, tokensWords } from '../spending'

export const NO_AGENT_SENTENCE = 'No agent is chosen for chat yet. Choose one in settings.'

export const NEVER_FINISHED =
  'This reply was never finished, because the tool was closed while it was being written.'

export const CHAT_HELP =
  'This chat answers from what the tool already holds on this computer, and it can look things up with the tool\'s commands. It never changes anything. Your messages and its replies are kept on this computer, in plain files you can read, move or delete; the tool never deletes one. Press Enter to send and Shift+Enter for a new line. After a long gap, a chat answered by opencode may not remember what was said before; the messages stored here are still there to read.'

/** What the reply looked at, in the order it first called each command. */
export function commandsLine(commands: ChatCommandUse[]): string | null {
  if (commands.length === 0) return null

  const order: string[] = []
  const held = new Map<string, { count: number; refused: boolean }>()

  for (const use of commands) {
    const found = held.get(use.command)

    if (found === undefined) {
      order.push(use.command)
      held.set(use.command, { count: 1, refused: use.result === 'Refused' })
    } else {
      found.count += 1
      found.refused ||= use.result === 'Refused'
    }
  }

  const parts = order.map((command) => {
    const { count, refused } = held.get(command)!
    const marks = [refused ? 'refused' : null, count > 1 ? `${count} times` : null].filter(
      (mark): mark is string => mark !== null,
    )
    const name = command.replaceAll('_', ' ')

    return marks.length === 0 ? name : `${name} (${marks.join(', ')})`
  })

  return `Looked at: ${parts.join(', ')}`
}

/** What the reply reported spending, or null when it reported nothing at all. */
export function spendingLine({
  usage,
  sizeInDollars,
}: {
  usage: ChatUsage | null
  sizeInDollars: number | null
}): string | null {
  const parts = [tokensWords(usage), dollarsWords(sizeInDollars)].filter(
    (part): part is string => part !== null,
  )

  return parts.length === 0 ? null : parts.join(', ')
}

/** A short word beside a reply whose state is not simply answered. */
export function replyNote(state: ChatReplyState | null): string | null {
  if (state === 'Failed') return 'did not finish'
  if (state === 'Stopped') return 'stopped'
  if (state === 'NeverAnswered') return 'never finished'

  return null
}

/** One set-aside chat as a row: what it first asked, and how long ago it began. */
export function earlierLine(listing: ChatListingView): { title: string; detail: string } {
  const messages = listing.messageCount === 1 ? '1 message' : `${listing.messageCount} messages`

  return {
    title: listing.firstQuestion ?? 'No question was asked',
    detail: `${ago(listing.startedAt)}, ${messages}`,
  }
}

/** The agent, model and, for Claude Code with a level set, the level, as the box draws them. */
export function usesLine(uses: ChatUses | null): string {
  if (uses === null) return ''

  const effort = (uses.effort ?? '').trim()

  return chatTakesEffort(uses.agent) && effort !== ''
    ? `${uses.agent}, ${uses.model}, ${effort} effort`
    : `${uses.agent}, ${uses.model}`
}
