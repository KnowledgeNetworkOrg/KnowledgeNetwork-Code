export const CHAT_BOX_HIDDEN_KEY = 'kn-code.chat-box-hidden'

/** Whether the chat box is hidden on this computer; a storage that refuses the question says no. */
export function readChatBoxHidden(storage: Pick<Storage, 'getItem'>): boolean {
  try {
    return storage.getItem(CHAT_BOX_HIDDEN_KEY) === '1'
  } catch {
    return false
  }
}

/** Remembers the person's choice; a storage that refuses to keep it is not a reason to fail. */
export function writeChatBoxHidden(
  storage: Pick<Storage, 'setItem' | 'removeItem'>,
  hidden: boolean,
): void {
  try {
    if (hidden) storage.setItem(CHAT_BOX_HIDDEN_KEY, '1')
    else storage.removeItem(CHAT_BOX_HIDDEN_KEY)
  } catch {
    // A blocked storage is a browser setting, not something the screen can fix.
  }
}
