import { describe, expect, it } from 'vitest'
import {
  CHAT_BOX_HIDDEN_KEY,
  readChatBoxHidden,
  writeChatBoxHidden,
} from './chatBoxPreference'

const storage = (stored: Record<string, string>) => ({
  getItem: (key: string) => stored[key] ?? null,
  setItem: (key: string, value: string) => {
    stored[key] = value
  },
  removeItem: (key: string) => {
    delete stored[key]
  },
})

describe('readChatBoxHidden', () => {
  it('NothingStored_IsFalse', () => {
    expect(readChatBoxHidden(storage({}))).toBe(false)
    expect(readChatBoxHidden(storage({ [CHAT_BOX_HIDDEN_KEY]: '0' }))).toBe(false)
    expect(readChatBoxHidden(storage({ [CHAT_BOX_HIDDEN_KEY]: 'yes' }))).toBe(false)
  })

  it('StorageThrows_IsFalse', () => {
    expect(
      readChatBoxHidden({
        getItem: () => {
          throw new Error('blocked')
        },
      }),
    ).toBe(false)
  })
})

describe('writeChatBoxHidden', () => {
  it('HiddenThenShown_StoresOneThenRemovesTheKey', () => {
    const stored: Record<string, string> = {}
    const box = storage(stored)

    writeChatBoxHidden(box, true)
    expect(stored[CHAT_BOX_HIDDEN_KEY]).toBe('1')
    expect(CHAT_BOX_HIDDEN_KEY).toBe('kn-code.chat-box-hidden')

    writeChatBoxHidden(box, false)
    expect(stored).toEqual({})
  })

  it('StorageThrows_DoesNotThrow', () => {
    const box = {
      setItem: () => {
        throw new Error('blocked')
      },
      removeItem: () => {
        throw new Error('blocked')
      },
    }

    expect(() => writeChatBoxHidden(box, true)).not.toThrow()
    expect(() => writeChatBoxHidden(box, false)).not.toThrow()
  })
})
