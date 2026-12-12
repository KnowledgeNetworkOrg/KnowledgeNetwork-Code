import { useCallback, useEffect, useRef, useState } from 'react'
import { readChatPlaces } from '../api/chats'

/**
 * The board's marks for cards that hold a chat. Read once each time the board shows with no
 * popup open; a key noted from a send is kept until the page closes, whatever a later read says.
 */
export function useChatMarks(active: boolean, popupOpen: boolean) {
  const [marks, setMarks] = useState<ReadonlySet<string>>(() => new Set())
  const noted = useRef<Set<string>>(new Set())
  const latestRead = useRef(0)

  useEffect(() => {
    if (!active || popupOpen) return

    const mine = ++latestRead.current
    const controller = new AbortController()

    void readChatPlaces('card', controller.signal)
      .then((places) => {
        if (mine !== latestRead.current) return

        const next = new Set(places.keys)
        for (const key of noted.current) next.add(key)
        setMarks(next)
      })
      .catch(() => {
        // The last good answer stays drawn.
      })

    return () => controller.abort()
  }, [active, popupOpen])

  const note = useCallback((key: string) => {
    noted.current.add(key)
    setMarks((current) => (current.has(key) ? current : new Set([...current, key])))
  }, [])

  return { marks, note }
}
