import { useCallback, useEffect, useRef, useState } from 'react'
import {
  listChats,
  readChat,
  readCurrentChat,
  sendChatMessage,
  sentenceOf,
  startFreshChat,
  stopChat,
  watchChatEvents,
  type ChatListingView,
  type ChatPlaceRef,
  type ChatView,
} from '../api/chats'
import {
  afterFeedEnd,
  applyLiveEvent,
  beginLive,
  type LiveReply,
} from '../components/chat/chatLive'
import { threadOf, writingReplyOf } from '../components/chat/chatThread'

interface Earlier {
  status: 'idle' | 'loading' | 'ready' | 'failed'
  listings: ChatListingView[]
  failure: string | null
}

const NO_EARLIER: Earlier = { status: 'idle', listings: [], failure: null }

/**
 * One place's chat: what is stored, the reply being written, and the actions the box offers.
 *
 * A read is numbered, so an answer that lands after a newer read was started never puts an older
 * state back. Going away aborts every request and closes the feed; it never stops the reply,
 * which belongs to the backend.
 */
export function useChat(place: ChatPlaceRef, options: { title: string | null; onSent?: () => void }) {
  const { title, onSent } = options
  const placeKind = place.kind
  const placeKey = place.key

  const [status, setStatus] = useState<'loading' | 'ready' | 'failed'>('loading')
  const [failure, setFailure] = useState<string | null>(null)
  const [chat, setChat] = useState<ChatView | null>(null)
  const [uses, setUses] = useState<{ agent: string; model: string } | null>(null)
  const [cannotSendBecause, setCannotSendBecause] = useState<string | null>(null)
  const [live, setLive] = useState<LiveReply | null>(null)
  const [sending, setSending] = useState(false)
  const [refusal, setRefusal] = useState<string | null>(null)
  const [viewing, setViewing] = useState<ChatView | null>(null)
  const [earlier, setEarlier] = useState<Earlier>(NO_EARLIER)
  const [showingSaved, setShowingSaved] = useState(false)
  const [announcement, setAnnouncement] = useState<string | null>(null)

  const abortRef = useRef<AbortController | null>(null)
  const feedRef = useRef<EventSource | null>(null)
  const readsRef = useRef(0)
  const chatRef = useRef<ChatView | null>(null)
  const liveRef = useRef<LiveReply | null>(null)
  const reopenedRef = useRef(0)
  const finishingRef = useRef<Promise<ChatView | null> | null>(null)
  const viewingReadRef = useRef(0)
  const sendingRef = useRef(false)
  const earlierStatusRef = useRef<Earlier['status']>('idle')
  const openFeedRef = useRef<(chatId: string) => void>(() => {})

  const readChatInto = useCallback(
    async (id: string, reportFailure = false): Promise<ChatView | null> => {
      const controller = abortRef.current
      if (controller === null) return null

      const mine = ++readsRef.current

      try {
        const stored = await readChat(id, controller.signal)
        if (controller.signal.aborted || mine !== readsRef.current) return null

        chatRef.current = stored
        setChat(stored)
        return stored
      } catch (caught) {
        // A later read, or leaving the card, is not a failure worth showing: what is drawn stays.
        if (controller.signal.aborted || mine !== readsRef.current) return null

        if (reportFailure) setRefusal(sentenceOf(caught))
        return null
      }
    },
    [],
  )

  const finishReply = useCallback(
    async (chatId: string) => {
      const current = liveRef.current
      if (current === null || current.chatId !== chatId || finishingRef.current !== null) return

      const pending = readChatInto(chatId, true)
      finishingRef.current = pending
      const stored = await pending
      if (finishingRef.current === pending) finishingRef.current = null

      if (abortRef.current?.signal.aborted) return
      if (stored === null) return

      if (current.outcome === 'Answered') setAnnouncement('The reply is finished.')
      else if (current.outcome === 'Stopped') setAnnouncement('The reply was stopped.')
      else if (current.outcome === 'Failed') setAnnouncement('The reply did not finish.')

      if (liveRef.current?.chatId === chatId) {
        liveRef.current = null
        setLive(null)
      }
    },
    [readChatInto],
  )

  const handleFeedEnd = useCallback(
    async (chatId: string) => {
      const controller = abortRef.current
      if (controller === null || controller.signal.aborted) return

      // The read that ends the reply also follows the feed's end: one read, not two racing ones.
      // When that read failed, the end is a second chance to read, so the box does not stay stuck.
      if (finishingRef.current !== null) {
        const finished = await finishingRef.current
        if (finished !== null || controller.signal.aborted) return
      }

      const stored = await readChatInto(chatId, true)
      if (stored === null || controller.signal.aborted) return

      const decision = afterFeedEnd(stored, reopenedRef.current)

      if (decision === 'follow-again') {
        reopenedRef.current += 1
        openFeedRef.current(chatId)
        return
      }

      if (decision === 'give-up') setShowingSaved(true)

      if (liveRef.current?.chatId === chatId) {
        liveRef.current = null
        setLive(null)
      }
    },
    [readChatInto],
  )

  const openFeed = useCallback(
    function open(chatId: string) {
      feedRef.current?.close()

      feedRef.current = watchChatEvents(
        chatId,
        (event) => {
          const current = liveRef.current
          if (current === null || current.chatId !== chatId) return

          const next = applyLiveEvent(current, event)
          if (next === current) return

          liveRef.current = next
          setLive(next)

          if (next.outcome !== null) void finishReply(chatId)
        },
        () => {
          void handleFeedEnd(chatId)
        },
      )
    },
    [finishReply, handleFeedEnd],
  )

  useEffect(() => {
    openFeedRef.current = openFeed
  }, [openFeed])

  const startRead = useCallback(() => {
    const controller = abortRef.current
    if (controller === null) return

    const mine = ++readsRef.current
    setStatus('loading')
    setFailure(null)

    readCurrentChat({ kind: placeKind, key: placeKey }, controller.signal)
      .then((current) => {
        if (controller.signal.aborted || mine !== readsRef.current) return

        chatRef.current = current.chat
        setChat(current.chat)
        setUses(current.uses)
        setCannotSendBecause(current.cannotSendBecause)
        setStatus('ready')

        const writing = writingReplyOf(current.chat)
        if (current.chat !== null && writing !== null) {
          const begun = beginLive(current.chat.id, writing)
          liveRef.current = begun
          setLive(begun)
          openFeed(current.chat.id)
        }
      })
      .catch((caught) => {
        if (controller.signal.aborted || mine !== readsRef.current) return

        setFailure(sentenceOf(caught))
        setStatus('failed')
      })
  }, [placeKind, placeKey, openFeed])

  useEffect(() => {
    const controller = new AbortController()
    abortRef.current?.abort()
    abortRef.current = controller

    readsRef.current += 1
    chatRef.current = null
    liveRef.current = null
    reopenedRef.current = 0
    finishingRef.current = null
    viewingReadRef.current = 0
    sendingRef.current = false
    earlierStatusRef.current = 'idle'

    setStatus('loading')
    setFailure(null)
    setChat(null)
    setUses(null)
    setCannotSendBecause(null)
    setLive(null)
    setSending(false)
    setRefusal(null)
    setViewing(null)
    setEarlier(NO_EARLIER)
    setShowingSaved(false)
    setAnnouncement(null)

    startRead()

    return () => {
      controller.abort()
      feedRef.current?.close()
      feedRef.current = null
    }
  }, [startRead])

  const send = useCallback(
    async (words: string): Promise<boolean> => {
      const controller = abortRef.current
      if (
        controller === null ||
        cannotSendBecause !== null ||
        words.trim() === '' ||
        sendingRef.current ||
        liveRef.current !== null ||
        writingReplyOf(chatRef.current) !== null
      ) {
        return false
      }

      sendingRef.current = true
      setSending(true)

      try {
        const sent = await sendChatMessage(
          { kind: placeKind, key: placeKey },
          words,
          title,
          controller.signal,
        )
        if (controller.signal.aborted) return false

        reopenedRef.current = 0
        setShowingSaved(false)
        setRefusal(null)
        setAnnouncement(null)

        const begun = beginLive(sent.chatId, sent.reply)
        liveRef.current = begun
        setLive(begun)
        openFeed(sent.chatId)
        void readChatInto(sent.chatId)
        onSent?.()

        return true
      } catch (caught) {
        if (!controller.signal.aborted) setRefusal(sentenceOf(caught))
        return false
      } finally {
        sendingRef.current = false
        setSending(false)
      }
    },
    [placeKind, placeKey, title, onSent, openFeed, readChatInto, cannotSendBecause],
  )

  const stop = useCallback(async () => {
    const current = chatRef.current
    const controller = abortRef.current
    if (current === null || controller === null) return

    try {
      await stopChat(current.id, controller.signal)
    } catch (caught) {
      if (controller.signal.aborted) return

      setRefusal(sentenceOf(caught))

      // A stop that lands as the reply ends is refused because nothing is being written: follow
      // the read already ending it rather than starting one that would supersede it.
      if (finishingRef.current !== null) {
        await finishingRef.current
        return
      }

      const stored = await readChatInto(current.id)
      if (
        stored !== null &&
        writingReplyOf(stored) === null &&
        liveRef.current?.chatId === current.id
      ) {
        liveRef.current = null
        setLive(null)
      }
    }
  }, [readChatInto])

  const startFresh = useCallback(async (): Promise<boolean> => {
    const controller = abortRef.current
    if (
      controller === null ||
      liveRef.current !== null ||
      writingReplyOf(chatRef.current) !== null
    ) {
      return false
    }

    try {
      const fresh = await startFreshChat({ kind: placeKind, key: placeKey }, controller.signal)
      if (controller.signal.aborted) return false

      chatRef.current = fresh
      setChat(fresh)
      setUses({ agent: fresh.agent, model: fresh.model })
      setViewing(null)
      setShowingSaved(false)
      setRefusal(null)
      setAnnouncement(null)
      earlierStatusRef.current = 'idle'
      setEarlier(NO_EARLIER)
      onSent?.()

      return true
    } catch (caught) {
      if (!controller.signal.aborted) setRefusal(sentenceOf(caught))
      return false
    }
  }, [placeKind, placeKey, onSent])

  const loadEarlier = useCallback(async () => {
    if (earlierStatusRef.current !== 'idle') return

    const controller = abortRef.current
    if (controller === null) return

    earlierStatusRef.current = 'loading'
    setEarlier({ status: 'loading', listings: [], failure: null })

    try {
      const list = await listChats({ kind: placeKind, key: placeKey }, controller.signal)
      if (controller.signal.aborted) return

      earlierStatusRef.current = 'ready'
      setEarlier({
        status: 'ready',
        listings: list.filter((listing) => !listing.isCurrent),
        failure: null,
      })
    } catch (caught) {
      if (controller.signal.aborted) return

      earlierStatusRef.current = 'failed'
      setEarlier({ status: 'failed', listings: [], failure: sentenceOf(caught) })
    }
  }, [placeKind, placeKey])

  const viewEarlier = useCallback(async (chatId: string) => {
    const controller = abortRef.current
    if (controller === null) return

    const mine = ++viewingReadRef.current

    try {
      const stored = await readChat(chatId, controller.signal)
      if (!controller.signal.aborted && mine === viewingReadRef.current) setViewing(stored)
    } catch (caught) {
      if (!controller.signal.aborted && mine === viewingReadRef.current) {
        setRefusal(sentenceOf(caught))
      }
    }
  }, [])

  const backToCurrent = useCallback(() => {
    viewingReadRef.current += 1
    setViewing(null)
  }, [])
  const dismissRefusal = useCallback(() => setRefusal(null), [])

  const writing = live !== null || writingReplyOf(chat) !== null

  return {
    status,
    failure,
    chat,
    uses,
    cannotSendBecause,
    refusal,
    dismissRefusal,
    rows: threadOf(viewing ?? chat, live),
    sending,
    writing,
    viewing,
    showingSaved,
    earlier,
    announcement,
    send,
    stop,
    startFresh,
    loadEarlier,
    viewEarlier,
    backToCurrent,
    tryAgain: startRead,
  }
}
