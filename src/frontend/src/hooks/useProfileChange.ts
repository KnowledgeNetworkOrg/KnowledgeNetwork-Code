import { useSyncExternalStore } from 'react'

const listeners = new Set<() => void>()
let version = 0

const subscribe = (listener: () => void) => {
  listeners.add(listener)

  return () => {
    listeners.delete(listener)
  }
}

const current = () => version

/** Tells every open view that a project's active profile changed. */
export const notifyProfileChange = () => {
  version += 1
  listeners.forEach((listener) => listener())
}

/** A number that changes whenever the active profile of a project does. */
export const useProfileChange = () => useSyncExternalStore(subscribe, current, () => 0)
