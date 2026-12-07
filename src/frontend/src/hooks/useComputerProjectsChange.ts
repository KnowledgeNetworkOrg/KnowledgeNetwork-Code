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

/** Tells every open view that this computer's list of projects was saved; returns the new number. */
export const notifyComputerProjectsChange = () => {
  version += 1
  listeners.forEach((listener) => listener())

  return version
}

/** A number that changes whenever this computer's list of projects is saved. */
export const useComputerProjectsChange = () => useSyncExternalStore(subscribe, current, () => 0)
