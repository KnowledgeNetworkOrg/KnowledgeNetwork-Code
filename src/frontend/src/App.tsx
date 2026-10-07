import { useState } from 'react'
import { BrowserRouter as Router, Navigate, useLocation } from 'react-router-dom'
import { BoardPage } from './pages/BoardPage'
import { RunsPage } from './pages/RunsPage'
import { SettingsPage } from './pages/SettingsPage'
import { HeldStartNotice } from './components/HeldStartNotice'
import { Navigation } from './components/Navigation'
import { useHeldStart } from './hooks/useHeldStart'
import { useMergedCards } from './hooks/useMergedCards'
import { NoticeSpot, useNoticeSpot } from './hooks/useNotice'
import { useRuns } from './hooks/useRuns'

/**
 * Two boards, side by side, one visible at a time.
 *
 * They are separate views on purpose and are never merged. The GitHub project board holds
 * decisions a person made about what needs doing; the run board holds facts about what this
 * machine is doing right now. Keeping them apart is what stops either drifting from the other,
 * because neither is a copy of anything.
 *
 * Both stay mounted and the pair slides sideways rather than one replacing the other. That is a
 * deliberate choice about how it reads: the run board is not somewhere you navigate away to, it is
 * the same workspace seen from a different angle, and sliding says that where a page load does not.
 *
 * The page out of sight is inert as well as hidden, so neither Tab nor a popup handing focus back
 * on its way out can land on a page nobody is looking at.
 *
 * Settings deliberately sits *outside* the slider. It is not a third angle on the same workspace,
 * and putting it on the slide would cost the slide its meaning.
 */

const VIEWS = ['/', '/runs'] as const

const SETTINGS_PATH = '/settings'

type View = (typeof VIEWS)[number]

function Shell() {
  const { pathname } = useLocation()
  const onSettings = pathname === SETTINGS_PATH
  const index = VIEWS.indexOf(pathname as View)

  // Runs are polled once here rather than by each screen, so the board can badge a card that is
  // being worked on without a second copy of the same list. Settings does not use them, but the
  // navigation's live count does, so polling continues there at the slower rate.
  const showingRuns = index === 1
  const runs = useRuns(showingRuns ? 2_000 : 5_000)

  // Held here, not in the board: the undo notice's five seconds outlive a slide to Runs or a
  // visit to Settings.
  const starts = useHeldStart(runs.runs, runs.refresh)
  const merges = useMergedCards()
  const [notices, setNotices] = useState<HTMLDivElement | null>(null)
  const spot = useNoticeSpot(notices)
  // The board's reads say whether GitHub is there; the shell's own notices need it too.
  const [offline, setOffline] = useState(false)

  if (!onSettings && index < 0) {
    return <Navigate to="/" replace />
  }

  return (
    <NoticeSpot value={spot}>
      <div className="min-h-screen bg-canopy">
        <Navigation runs={runs.runs} />

        {onSettings ? (
          <SettingsPage />
        ) : (
          <div className="overflow-x-hidden">
            <div
              className="flex transition-transform duration-300 ease-out"
              style={{ width: '200%', transform: `translateX(-${index * 50}%)` }}
            >
              <div className="w-1/2 shrink-0" aria-hidden={showingRuns} inert={showingRuns}>
                <BoardPage
                  active={!showingRuns}
                  runs={runs.runs}
                  waiting={starts.waiting}
                  holding={starts.held?.card.itemId ?? null}
                  onHold={starts.hold}
                  merged={merges.merged}
                  onMerged={merges.add}
                  onRunsChanged={runs.refresh}
                  onOffline={setOffline}
                />
              </div>

              <div className="w-1/2 shrink-0" aria-hidden={!showingRuns} inert={!showingRuns}>
                <RunsPage
                  runs={runs.runs}
                  queue={runs.queue}
                  error={runs.error}
                  hasLoaded={runs.hasLoaded}
                  onChanged={runs.refresh}
                  onMerged={merges.add}
                  offline={offline}
                />
              </div>
            </div>
          </div>
        )}

        {/* The floating notices' one place, bottom centre, outside the sliding pair for the reason
            the popup is drawn on the body (OpenedCard). */}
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
