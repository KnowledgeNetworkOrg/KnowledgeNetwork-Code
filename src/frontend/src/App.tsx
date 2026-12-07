import { useEffect, useState } from 'react'
import { BrowserRouter as Router, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { BoardPage } from './pages/BoardPage'
import { SettingsPage } from './pages/SettingsPage'
import { HeldStartNotice } from './components/HeldStartNotice'
import { Navigation } from './components/Navigation'
import { useHeldStart } from './hooks/useHeldStart'
import { useMergedCards } from './hooks/useMergedCards'
import { NoticeSpot, useNoticeSpot } from './hooks/useNotice'
import { useRuns } from './hooks/useRuns'
import { useProjects } from './hooks/useProjects'
import { useComputerProjects } from './hooks/useComputerProjects'
import { listedProjects, removalRefusal } from './components/computerProjects'
import { samePath } from './pages/settingsScopes'
import { notifyProfileChange, useProfileChange } from './hooks/useProfileChange'
import { ApiError, messageOf } from './api/http'
import {
  clearActiveProfile,
  fetchProjectProfile,
  setActiveProfile,
  type ProjectProfile,
} from './api/settings'
import { ProjectStore, type BoardProject, type NeedsYouItem, type ProjectMenuManage } from './ds/components'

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

  // The shown project is the header's, so it lives here: the menu and the board must never disagree.
  const catalogue = useProjects()
  const computer = useComputerProjects()
  const listed = listedProjects(computer.view, catalogue)
  // The computer's projects lead, in its order, so the menu's first board is the one read when
  // nothing is picked.
  const rank = (id: string) => {
    const at = listed.findIndex((one) => one.key === id)
    return at < 0 ? listed.length : at
  }
  const projects: BoardProject[] = catalogue
    .map((p, at) => ({ p, at }))
    .sort((one, other) => rank(one.p.id) - rank(other.p.id) || one.at - other.at)
    .map(({ p }) => ({
      key: p.id,
      name: p.title,
      group: p.owner ?? undefined,
      layout: p.layout ?? undefined,
      detail: p.repository ?? undefined,
      open: p.open,
    }))
  // Only a person's pick is remembered; null reads the first board a listed project names, so
  // changing that list still changes the board. `shown` is whichever board the last read drew.
  const [project, setProject] = useState<string | null>(() => ProjectStore.read())
  const [shown, setShown] = useState<string | null>(null)
  // The shown board's key, which is the project whose profile the header shows.
  const [shownKey, setShownKey] = useState<{ owner: string; number: number } | null>(null)
  const [profile, setProfile] = useState<ProjectProfile | null>(null)
  const [profileBusy, setProfileBusy] = useState(false)
  const [profileError, setProfileError] = useState<string | null>(null)
  const profileChange = useProfileChange()
  const shownOwner = shownKey?.owner
  const shownNumber = shownKey?.number

  useEffect(() => {
    if (shownOwner === undefined || shownNumber === undefined) {
      setProfile(null)
      setProfileError(null)
      return
    }

    const controller = new AbortController()

    fetchProjectProfile(shownOwner, shownNumber, controller.signal)
      .then((next) => {
        if (controller.signal.aborted) return
        setProfile(next)
        setProfileError(null)
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setProfile(null)
        // A board that is no project's key has no profile, and says nothing about it.
        setProfileError(caught instanceof ApiError && caught.status === 404 ? null : messageOf(caught))
      })

    return () => controller.abort()
  }, [shownOwner, shownNumber, profileChange])

  const chooseProfile = async (name: string | null) => {
    if (shownOwner === undefined || shownNumber === undefined) return

    setProfileBusy(true)

    try {
      const next =
        name === null
          ? await clearActiveProfile(shownOwner, shownNumber)
          : await setActiveProfile(shownOwner, shownNumber, name)

      setProfile(next)
      setProfileError(null)
      notifyProfileChange()
    } catch (caught) {
      setProfileError(messageOf(caught))
    } finally {
      setProfileBusy(false)
    }
  }

  const chooseProject = (key: string | null) => {
    if (!onSettings && key === (project ?? shown)) return
    setProject(key)
    ProjectStore.write(key)
    // The menu is the way back to the board: the brand and the board's tab used to be.
    if (key !== null && onSettings) navigate(BOARD_PATH)
  }

  // Held here, not in the board: the undo notice's five seconds outlive a visit to Settings.
  const starts = useHeldStart(runs.runs, runs.refresh)
  const merges = useMergedCards()
  const [notices, setNotices] = useState<HTMLDivElement | null>(null)
  const spot = useNoticeSpot(notices)
  // The board's reads say whether GitHub is there; the shell's own notices need it too.
  const [offline, setOffline] = useState(false)
  const [openItem, setOpenItem] = useState<string | null>(null)

  const manage: ProjectMenuManage | undefined =
    computer.view === null
      ? undefined
      : {
          listed,
          onMove: computer.move,
          onRemove: computer.remove,
          onAdd: computer.add,
          removeRefusal: (path) =>
            removalRefusal(
              runs.runs,
              computer.view?.projects.find((one) => samePath(one.path, path))?.repository ?? null,
            ),
        }

  const pickFromBell = (item: NeedsYouItem) => {
    setOpenItem(String(item.key))
    if (onSettings) navigate(BOARD_PATH)
  }

  if (!onSettings && pathname !== BOARD_PATH) {
    return <Navigate to={BOARD_PATH} replace />
  }

  return (
    <NoticeSpot value={spot}>
      <div data-app-shell="" className="flex h-screen flex-col bg-canopy">
        <Navigation
          runs={runs.runs}
          onPick={pickFromBell}
          projects={projects}
          project={project ?? shown ?? undefined}
          onProject={chooseProject}
          manage={manage}
          profile={profile}
          profileBusy={profileBusy}
          profileError={profileError}
          onProfile={(name) => void chooseProfile(name)}
          onSettings={onSettings}
        />

        {onSettings ? (
          <div className="min-h-0 flex-1 overflow-y-auto">
            <SettingsPage onClose={() => navigate(BOARD_PATH)} />
          </div>
        ) : (
          <BoardPage
            project={project}
            onProject={chooseProject}
            onShown={(next) => {
              setShown(next.projectId)
              setShownKey(
                next.owner !== null && next.number !== null
                  ? { owner: next.owner, number: next.number }
                  : null,
              )
            }}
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
