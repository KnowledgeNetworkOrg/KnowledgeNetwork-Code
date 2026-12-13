import { useEffect, useRef, useState } from 'react'
import { CARD_POPUP_INSET, CARD_POPUP_PANE_AT } from '../ds/components'
import { chatPaneShown } from '../components/cardChatParts'
import { readChatBoxHidden, writeChatBoxHidden } from '../components/chatBoxPreference'

// The window width at which the popup's body has room for the pane beside the card: the body, the
// popup's margins and its two border pixels.
const WIDE_AT = CARD_POPUP_PANE_AT + CARD_POPUP_INSET.left + CARD_POPUP_INSET.right + 2

// The page's width without a scrollbar, as the popup's fixed backdrop is: a media query counts the
// scrollbar too and could call a window wide when the popup's body is too narrow.
const isWide = () => typeof document !== 'undefined' && document.documentElement.clientWidth >= WIDE_AT

export function useCardChatPane() {
  const [hidden, setHidden] = useState(() => {
    try {
      return readChatBoxHidden(window.localStorage)
    } catch {
      return false
    }
  })
  const [wide, setWide] = useState(isWide)
  const [asked, setAsked] = useState(false)
  const buttonBox = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    const measure = () => setWide(isWide())
    window.addEventListener('resize', measure)
    return () => window.removeEventListener('resize', measure)
  }, [])

  const shown = chatPaneShown(wide, hidden, asked)

  const toggle = () => {
    if (wide) {
      // Worked out here, not inside a state updater: the write must not happen during render work.
      const next = !hidden
      setHidden(next)
      try {
        writeChatBoxHidden(window.localStorage, next)
      } catch {
        // The choice still holds for this opening; only the memory of it is refused.
      }
      return
    }

    setAsked(!asked)
  }

  const hide = () => {
    if (shown) toggle()
    buttonBox.current?.querySelector('button')?.focus()
  }

  return { shown, toggle, hide, buttonBox }
}
