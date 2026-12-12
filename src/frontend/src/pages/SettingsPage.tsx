import { useCallback, useEffect, useRef, useState } from 'react'
import { Check, Save } from 'lucide-react'
import { useSearchParams } from 'react-router-dom'
import { IconButton, LoadingLine, Notice, Spinner } from '../ds/components'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { messageOf } from '../api/http'
import {
  clearActiveProfile,
  fetchProjectProfile,
  fetchSettings,
  saveSettings,
  setActiveProfile,
  settled,
  type ProjectView,
  type SettingsView,
  type ToolSettings,
} from '../api/settings'
import { notifyProfileChange, useProfileChange } from '../hooks/useProfileChange'
import {
  notifyComputerProjectsChange,
  useComputerProjectsChange,
} from '../hooks/useComputerProjectsChange'
import { AgentsTab } from './AgentsTab'
import { ComputerTab } from './ComputerTab'
import { ProjectTab } from './ProjectTab'
import { SettingsTabStrip, type SettingsTabOption } from './SettingsTabStrip'
import { YouTab } from './YouTab'
import {
  ignoredValueScope,
  oldBoardScope,
  projectLabel,
  queryOfTab,
  samePath,
  tabDomId,
  tabKey,
  tabOfSearch,
  type ScopePlacement,
  type SettingsTab,
} from './settingsScopes'

/** Whether two point maps hold the same points, whatever order their keys were written in. */
const samePoints = (one: Record<string, number>, other: Record<string, number>) => {
  const keys = Object.keys(one)

  return keys.length === Object.keys(other).length && keys.every((key) => one[key] === other[key])
}

const sameList = (one: string[], other: string[]) =>
  one.length === other.length && one.every((value, at) => value === other[at])

/**
 * Whether the page holds exactly what the server sent. The point map is compared without order,
 * because deleting and re-adding a row moves its key to the end without changing the setting.
 */
const sameSettings = (one: ToolSettings, other: ToolSettings) => {
  const { harnesses: oneHarnesses, ...oneRest } = one
  const { harnesses: otherHarnesses, ...otherRest } = other

  return (
    JSON.stringify(oneRest) === JSON.stringify(otherRest) &&
    samePoints(oneHarnesses.compactAt, otherHarnesses.compactAt)
  )
}

/**
 * Settings — not a third board.
 *
 * The two boards slide sideways because they are two angles on one workspace. This is not a third
 * angle on that workspace, so it sits off the slider entirely. Keeping it off is what keeps the
 * slide meaning something.
 *
 * The board and its column mapping belong to the team and live in each project's shared
 * `.kncode/settings.json` on GitHub, read at the branch this computer picks; each project's tab
 * shows them and where they came from. What it writes is this computer's file, this person's file,
 * and a project's personal file when its active profile changes.
 */
export function SettingsPage({ onClose }: { onClose: () => void }) {
  const [view, setView] = useState<SettingsView | null>(null)
  const [draft, setDraft] = useState<ToolSettings | null>(null)
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [agentsFailed, setAgentsFailed] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [switching, setSwitching] = useState<string | null>(null)
  const [searchParams, setSearchParams] = useSearchParams()

  const load = useCallback(async (signal?: AbortSignal) => {
    try {
      const read = await fetchSettings(signal)
      if (signal?.aborted) return
      const next = { ...read, settings: settled(read.settings) }
      setView(next)
      setDraft(next.settings)
      setError(null)
    } catch (caught) {
      if (signal?.aborted) return
      setError(messageOf(caught))
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    return () => controller.abort()
  }, [load])

  // The side menu saves the list of projects too. Only that list is taken from the new read: the
  // draft may hold other edits nobody has saved yet. Its branch picks stay, but for checkouts no
  // longer listed; unsaved edits to the list itself give way to the saved one, and the page says so.
  const computerChange = useComputerProjectsChange()
  const handledComputer = useRef(computerChange)
  const [listReplaced, setListReplaced] = useState(false)
  const held = useRef({ view, draft })

  useEffect(() => {
    held.current = { view, draft }
  }, [view, draft])

  useEffect(() => {
    if (computerChange === handledComputer.current) return
    handledComputer.current = computerChange

    const controller = new AbortController()

    fetchSettings(controller.signal)
      .then((read) => {
        if (controller.signal.aborted) return
        const next = { ...read, settings: settled(read.settings) }
        const stored = next.settings.computer
        const { view: before, draft: current } = held.current

        setView(next)

        if (current === null) {
          setDraft(next.settings)
          return
        }

        if (
          before !== null &&
          !sameList(before.settings.computer.homeRepositories, current.computer.homeRepositories)
        ) {
          setListReplaced(true)
        }

        setDraft({
          ...current,
          computer: {
            ...current.computer,
            homeRepositories: stored.homeRepositories,
            pickedBranches: current.computer.pickedBranches.filter((pick) =>
              stored.homeRepositories.some((path) => samePath(path, pick.path)),
            ),
          },
        })
      })
      .catch((caught: unknown) => {
        if (!controller.signal.aborted) setError(messageOf(caught))
      })

    return () => controller.abort()
  }, [computerChange])

  // A switch made elsewhere, the header's included, changes these blocks too. Only the profiles are
  // read again: the draft may hold edits nobody has saved yet.
  const handledChange = useRef(0)
  const profileChange = useProfileChange()

  useEffect(() => {
    if (profileChange === handledChange.current) return
    handledChange.current = profileChange

    const controller = new AbortController()
    const keyed = (view?.projects ?? []).flatMap((one) =>
      one.key === null || one.owner === null || one.number === null
        ? []
        : [{ path: one.path, owner: one.owner, number: one.number }],
    )

    Promise.all(
      keyed.map((one) =>
        fetchProjectProfile(one.owner, one.number, controller.signal)
          .then((next) => ({ path: one.path, next }))
          .catch(() => null),
      ),
    ).then((answers) => {
      if (controller.signal.aborted) return

      setView((current) =>
        current === null
          ? current
          : {
              ...current,
              projects: current.projects.map((one) => {
                const found = answers.find((answer) => answer?.path === one.path)

                return found ? { ...one, profile: found.next } : one
              }),
            },
      )
    })

    return () => controller.abort()
  }, [profileChange, view])

  useEffect(() => {
    const controller = new AbortController()

    fetchAgents(controller.signal)
      .then((next) => {
        if (!controller.signal.aborted) setAgents(next)
      })
      .catch(() => {
        if (!controller.signal.aborted) setAgentsFailed(true)
      })

    return () => controller.abort()
  }, [])

  const projects = view?.projects ?? []
  const projectPaths = projects.map((one) => one.path)
  const chosen = tabOfSearch(searchParams.toString(), projectPaths)
  const chosenKey = tabKey(chosen)
  const canonical = queryOfTab(chosen)
  const placement: ScopePlacement = {
    userFilePath: view?.userFilePath ?? '',
    computerFilePath: view?.computerFilePath ?? '',
    projectPaths,
  }

  const tabs: Array<SettingsTabOption & { tab: SettingsTab }> = [
    { id: 'computer', label: 'This computer', tab: { kind: 'computer' } },
    { id: 'agents', label: 'Agents', tab: { kind: 'agents' } },
    { id: 'you', label: 'You', tab: { kind: 'you' } },
    ...projects.map((project) => ({
      id: tabKey({ kind: 'project', path: project.path }),
      label: projectLabel(project),
      tab: { kind: 'project', path: project.path } as SettingsTab,
    })),
  ]

  // Plain `/settings`, an unknown tab and a project that has gone all land on This computer, and
  // the address is replaced so Back leaves Settings in one step.
  useEffect(() => {
    if (view === null || searchParams.toString() === canonical) return
    setSearchParams(new URLSearchParams(canonical), { replace: true })
  }, [view, searchParams, canonical, setSearchParams])

  const chooseTab = (id: string) => {
    const option = tabs.find((one) => one.id === id)
    if (option === undefined) return

    setSearchParams(new URLSearchParams(queryOfTab(option.tab)), { replace: true })
  }

  const inScope = (tab: SettingsTab) => tabKey(tab) === chosenKey
  const ignoredIn = (tab: SettingsTab) =>
    view === null
      ? []
      : view.ignored.filter((one) => tabKey(ignoredValueScope(one, placement)) === tabKey(tab))
  const oldBoardsIn = (tab: SettingsTab) =>
    view === null
      ? []
      : view.oldBoards.filter((one) => tabKey(oldBoardScope(one, placement)) === tabKey(tab))

  const chosenProject =
    chosen.kind === 'project'
      ? (projects.find((one) => samePath(one.path, chosen.path)) ?? null)
      : null

  const save = async () => {
    if (!draft) return

    setIsSaving(true)
    setError(null)

    try {
      const saved = await saveSettings(draft)
      const next = { ...saved, settings: settled(saved.settings) }
      setView(next)
      setDraft(next.settings)
      setSavedAt(new Date())
      setListReplaced(false)
      // Any save can change what the menu shows: the list, or a pick that names another board.
      handledComputer.current = notifyComputerProjectsChange()
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setIsSaving(false)
    }
  }

  const switchProfile = async (project: ProjectView, name: string | null) => {
    const profile = project.profile
    if (profile?.owner == null || profile.number == null) return

    setSwitching(project.path)
    setError(null)

    try {
      const next =
        name === null
          ? await clearActiveProfile(profile.owner, profile.number)
          : await setActiveProfile(profile.owner, profile.number, name)

      setView((current) =>
        current === null
          ? current
          : {
              ...current,
              projects: current.projects.map((one) =>
                one.path === project.path ? { ...one, profile: next } : one,
              ),
            },
      )
      notifyProfileChange()
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setSwitching(null)
    }
  }

  const isDirty = view !== null && draft !== null && !sameSettings(view.settings, draft)

  // A pick equal to the default branch is removed, so the project follows it if GitHub changes it.
  // A changed pick keeps its place, so picking the saved branch again leaves Save unlit.
  const setPick = (path: string, branch: string | null) => {
    if (!draft) return

    const picks = draft.computer.pickedBranches
    const had = picks.some((one) => samePath(one.path, path))

    setDraft({
      ...draft,
      computer: {
        ...draft.computer,
        pickedBranches:
          branch === null
            ? picks.filter((one) => !samePath(one.path, path))
            : had
              ? picks.map((one) => (samePath(one.path, path) ? { ...one, branch } : one))
              : [...picks, { path: path.trim(), branch }],
      },
    })
  }

  const pickOf = (path: string) =>
    draft?.computer.pickedBranches.find((one) => samePath(one.path, path))?.branch ?? null

  return (
    <div className="mx-auto flex h-full max-w-3xl flex-col p-6">
      <header className="mb-6 flex shrink-0 items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-ink-1">Settings</h2>
          <p className="mt-1 text-sm text-ink-2">
            The board and its column mapping belong to each project and are committed in its
            repository. This page names the checkouts this computer serves, and holds your own
            settings.
          </p>
        </div>
        <IconButton tone="chrome" size={24} title="Back to the board" onClick={onClose} />
      </header>

      {listReplaced && (
        <Notice tone="caution" title="The projects changed in the side menu" style={{ marginBottom: 24 }}>
          The list of projects below is the one the side menu just saved. Your unsaved changes to
          that list here were replaced.
        </Notice>
      )}

      {error && (
        <Notice tone="danger" title="That did not work" style={{ marginBottom: 24 }}>
          {error}
        </Notice>
      )}

      {draft === null && !error && <LoadingLine />}

      {draft && view && (
        <>
          <SettingsTabStrip tabs={tabs} selected={chosenKey} onChoose={chooseTab} />

          <div
            role="tabpanel"
            id="settings-panel"
            aria-labelledby={tabDomId(chosenKey)}
            className="min-h-0 flex-1 overflow-y-auto"
          >
            {inScope({ kind: 'computer' }) && (
              <ComputerTab
                settings={draft}
                onChange={setDraft}
                ignored={ignoredIn({ kind: 'computer' })}
                oldBoards={oldBoardsIn({ kind: 'computer' })}
                computerFilePath={view.computerFilePath}
              />
            )}

            {inScope({ kind: 'agents' }) && (
              <AgentsTab
                harnesses={draft.harnesses}
                saved={view.settings.harnesses}
                chat={draft.chat}
                onChatChange={(chat) => setDraft({ ...draft, chat })}
                agents={agents}
                agentsFailed={agentsFailed}
                onChange={(harnesses) => setDraft({ ...draft, harnesses })}
                userFilePath={view.userFilePath}
              />
            )}

            {inScope({ kind: 'you' }) && (
              <YouTab
                settings={draft}
                onChange={setDraft}
                ignored={ignoredIn({ kind: 'you' })}
                userFilePath={view.userFilePath}
                levels={view.levels}
                projects={view.projects}
              />
            )}

            {chosenProject !== null && (
              <ProjectTab
                key={chosenProject.path}
                project={chosenProject}
                draftBranch={pickOf(chosenProject.path)}
                onPick={(branch) => setPick(chosenProject.path, branch)}
                switching={switching === chosenProject.path}
                onSwitch={(name) => void switchProfile(chosenProject, name)}
                ignored={ignoredIn(chosen)}
                oldBoards={oldBoardsIn(chosen)}
                computerFilePath={view.computerFilePath}
              />
            )}
          </div>

          <div className="mt-6 flex shrink-0 flex-wrap items-center gap-4 border-t border-rule pt-4">
            <button
              type="button"
              onClick={() => void save()}
              disabled={isSaving || !isDirty}
              className="flex items-center gap-2 rounded-lg bg-primary px-4 py-2 text-sm font-medium text-ink-inverse transition-colors hover:bg-primary-ink disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
            >
              {isSaving ? <Spinner size={16} /> : <Save size={16} />}
              {isDirty ? 'Save' : 'Saved'}
            </button>

            {savedAt && !isDirty && (
              <span className="flex items-center gap-1.5 text-sm text-ink-accent">
                <Check size={15} />
                Saved at {savedAt.toLocaleTimeString(undefined, { timeStyle: 'medium' })}
              </span>
            )}
          </div>
        </>
      )}
    </div>
  )
}
