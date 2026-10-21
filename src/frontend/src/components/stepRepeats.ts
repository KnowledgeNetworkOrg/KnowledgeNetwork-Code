import type { Run } from '../api/runs'

/** How many times a step's name has come up in the run, up to and including this step. */
export const timesOf = (run: Run, position: number) => {
  const name = run.steps[position].name.toLowerCase()

  return run.steps.slice(0, position + 1).filter((step) => step.name.toLowerCase() === name).length
}

// The engine's Round numbers a loop's rounds, and a loop's first Fix and Review already carry
// Round 1, so "×N" is how many times the name has come up in the run, which Round does not say.
/** The nth time a step's name has run in the run, for the stop's "×n": undefined the first time. */
export const repeatOf = (run: Run, position: number) => {
  const times = timesOf(run, position)

  return times > 1 ? times : undefined
}
