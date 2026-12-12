export const CHAT_PANE_KEY = 'kn-code.chat-pane'

/** Whether the chat pane is open on this computer; a storage that refuses the question says no. */
export function readChatPaneOpen(storage: Pick<Storage, 'getItem'>): boolean {
  try {
    return storage.getItem(CHAT_PANE_KEY) === '1'
  } catch {
    return false
  }
}

/** Remembers the person's choice; a storage that refuses to keep it is not a reason to fail. */
export function writeChatPaneOpen(
  storage: Pick<Storage, 'setItem' | 'removeItem'>,
  open: boolean,
): void {
  try {
    if (open) storage.setItem(CHAT_PANE_KEY, '1')
    else storage.removeItem(CHAT_PANE_KEY)
  } catch {
    // A blocked storage is a browser setting, not something the screen can fix.
  }
}
