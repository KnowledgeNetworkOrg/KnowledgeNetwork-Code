import { useCallback, useEffect, useRef, useState } from 'react'
import { messageOf } from '../api/http'
import { fetchSettings, saveSettings, type SettingsView } from '../api/settings'
import { withAdded, withMoved, withRemoved } from '../components/computerProjects'
import { notifyComputerProjectsChange, useComputerProjectsChange } from './useComputerProjectsChange'

/**
 * This computer's settings as the side menu needs them, and its edits to the list of projects.
 *
 * Each edit reads the settings, applies itself to the list just read, and saves; every other
 * setting goes back as it was read. Edits wait for each other, so two never save from the same
 * read. A failed read leaves the menu with whatever it had.
 */
export function useComputerProjects() {
  const [view, setView] = useState<SettingsView | null>(null)
  const change = useComputerProjectsChange()
  // The change this hook's own save made, which it already holds. Not the last change read: React
  // runs a mount's effect twice in development, and the second run must read again.
  const own = useRef<number | null>(null)
  const queue = useRef<Promise<unknown>>(Promise.resolve())

  useEffect(() => {
    if (change === own.current) return

    const controller = new AbortController()

    fetchSettings(controller.signal)
      .then((next) => {
        if (!controller.signal.aborted) setView(next)
      })
      .catch(() => {})

    return () => controller.abort()
  }, [change])

  /** Resolves to the refusal in words, or null once saved. */
  const edit = useCallback((apply: (paths: string[]) => string[] | string) => {
    const done = queue.current.then(async (): Promise<string | null> => {
      try {
        const fresh = await fetchSettings()
        const homeRepositories = apply(fresh.settings.computer.homeRepositories)
        if (typeof homeRepositories === 'string') return homeRepositories

        const saved = await saveSettings({
          ...fresh.settings,
          computer: { ...fresh.settings.computer, homeRepositories },
        })

        setView(saved)
        // Set before the effect compares: outside a React event, the render the notice causes
        // comes after this line.
        own.current = notifyComputerProjectsChange()

        return null
      } catch (caught) {
        return messageOf(caught)
      }
    })

    queue.current = done

    return done
  }, [])

  const add = useCallback((path: string) => edit((paths) => withAdded(paths, path)), [edit])
  const remove = useCallback((path: string) => edit((paths) => withRemoved(paths, path)), [edit])
  const move = useCallback(
    (path: string, to: number) => edit((paths) => withMoved(paths, path, to)),
    [edit],
  )

  return { view, add, remove, move }
}
