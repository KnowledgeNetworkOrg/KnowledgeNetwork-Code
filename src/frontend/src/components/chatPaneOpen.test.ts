import { describe, expect, it } from 'vitest'
import { CHAT_PANE_KEY, readChatPaneOpen, writeChatPaneOpen } from './chatPaneOpen'

const storage = (stored: Record<string, string>) => ({
  getItem: (key: string) => stored[key] ?? null,
  setItem: (key: string, value: string) => {
    stored[key] = value
  },
  removeItem: (key: string) => {
    delete stored[key]
  },
})

describe('readChatPaneOpen', () => {
  it('readChatPaneOpen_NothingStoredOrNotOne_IsClosed', () => {
    expect(readChatPaneOpen(storage({}))).toBe(false)
    expect(readChatPaneOpen(storage({ [CHAT_PANE_KEY]: '0' }))).toBe(false)
    expect(readChatPaneOpen(storage({ [CHAT_PANE_KEY]: 'yes' }))).toBe(false)
  })

  it('readChatPaneOpen_AfterWriteOpenThenClosed_ReadsOpenThenClosed', () => {
    const stored: Record<string, string> = {}
    const pane = storage(stored)

    writeChatPaneOpen(pane, true)
    expect(stored[CHAT_PANE_KEY]).toBe('1')
    expect(CHAT_PANE_KEY).toBe('kn-code.chat-pane')
    expect(readChatPaneOpen(pane)).toBe(true)

    writeChatPaneOpen(pane, false)
    expect(stored).toEqual({})
    expect(readChatPaneOpen(pane)).toBe(false)
  })

  it('readChatPaneOpen_StorageThrows_IsClosedAndWriteDoesNotThrow', () => {
    const broken = {
      getItem: () => {
        throw new Error('blocked')
      },
      setItem: () => {
        throw new Error('blocked')
      },
      removeItem: () => {
        throw new Error('blocked')
      },
    }

    expect(readChatPaneOpen(broken)).toBe(false)
    expect(() => writeChatPaneOpen(broken, true)).not.toThrow()
    expect(() => writeChatPaneOpen(broken, false)).not.toThrow()
  })
})
