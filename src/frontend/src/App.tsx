import { useState } from 'react'
import { BrowserRouter as Router, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { BoardPage } from './pages/BoardPage'
import { SettingsPage } from './pages/SettingsPage'
import { HeldStartNotice } from './components/HeldStartNotice'
import { Navigation } from './components/Navigation'
import { useHeldStart } from './hooks/useHeldStart'
import { useMergedCards } from './hooks/useMergedCards'
import { NoticeSpot, useNoticeSpot } from './hooks/useNotice'
import { useRuns } from './hooks/useRuns'
import type { NeedsYouItem } from './ds/components'

/**
 * The project board, with Settings beside it.
 *
 * There is one board: a card's popup now does everything the run board did for that card, so the
 * two are no longer separate views. Settings deliberately sits apart — it is not a second angle on
 * the same workspace.
 *
 * Any other path is sent to the board, so a link saved before the run board was folded in still
 * lands somewhere.
 */

const BOARD_PATH = '/'

const SETTINGS_PATH = '/settings'

function Shell() {
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const onSettings = pathname === SETTINGS_PATH

  // Runs are polled once here rather than by the board, so a card being worked on can be badged
  // without a second copy of the same list.
  const runs = useRuns(5_000)

  // Held here, not in the board: the undo notice's five seconds outlive a visit to Settings.
  const starts = useHeldStart(runs.runs, runs.refresh)
  const merges = useMergedCards()
  const [notices, setNotices] = useState<HTMLDivElement | null>(null)
  const spot = useNoticeSpot(notices)
  // The board's reads say whether GitHub is there; the shell's own notices need it too.
  const [offline, setOffline] = useState(false)
  const [openItem, setOpenItem] = useState<string | null>(null)

  const pickFromBell = (item: NeedsYouItem) => {
    setOpenItem(String(item.key))
    if (onSettings) navigate(BOARD_PATH)
  }

  if (!onSettings && pathname !== BOARD_PATH) {
    return <Navigate to={BOARD_PATH} replace />
  }

  return (
    <NoticeSpot value={spot}>
      <div className="flex h-screen flex-col bg-canopy">
        <Navigation runs={runs.runs} onPick={pickFromBell} />

        {onSettings ? (
          <div className="min-h-0 flex-1 overflow-y-auto">
            <SettingsPage />
          </div>
        ) : (
          <BoardPage
            runs={runs.runs}
            waiting={starts.waiting}
            holding={starts.held?.card.itemId ?? null}
            onHold={starts.hold}
            merged={merges.merged}
            onMerged={merges.add}
            onRunsChanged={runs.refresh}
            onOffline={setOffline}
            openItem={openItem}
            onOpenItem={() => setOpenItem(null)}
          />
        )}

        {/* The floating notices' one place, bottom centre, outside the board for the reason the
            popup is drawn on the body (OpenedCard). */}
        <div
          ref={setNotices}
          style={{
            position: 'fixed',
            bottom: 24,
            left: 0,
            right: 0,
            margin: '0 auto',
            width: 'fit-content',
            zIndex: 50,
            display: 'flex',
            flexDirection: 'column',
            gap: 8,
          }}
        >
          <HeldStartNotice starts={starts} offline={offline} />
        </div>
      </div>
    </NoticeSpot>
  )
}

function App() {
  return (
    <Router>
      <Shell />
    </Router>
  )
}

export default App
