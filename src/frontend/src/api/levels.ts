/**
 * Helpers over the review levels the server serves with the settings (ADR-013 §3).
 *
 * The server owns the names, the one-line descriptions, what the second reviewer does and which
 * levels are offered; this file only chooses among them. When the settings could not be read there
 * are no levels, and the pick says nothing: a run then starts at the default in Settings, which
 * only the server knows.
 */
import type { ReviewLevel } from './settings'

/** The level a run uses when neither the person nor Settings names one. */
export const DEFAULT_LEVEL = 'Balanced'

/** The levels the pick offers now. */
export const offeredLevels = (levels: ReviewLevel[]) => levels.filter((level) => level.offered)

/** The level a stored name stands for, ignoring case and spaces as the backend does, or null. */
const levelCalled = (name: string | null | undefined, among: ReviewLevel[]) =>
  among.find((level) => level.name.toLowerCase() === (name ?? '').trim().toLowerCase()) ?? null

/**
 * The level to preselect: the configured default when the pick offers it, and Balanced otherwise.
 * Empty when there is nothing to pick from, which a start request leaves out.
 */
export const preselectedLevel = (configured: string | null | undefined, levels: ReviewLevel[]) => {
  const offered = offeredLevels(levels)
  return (levelCalled(configured, offered) ?? levelCalled(DEFAULT_LEVEL, offered))?.name ?? ''
}

/**
 * What the second reviewer does at the level named, as the server serves it, or null at a level
 * where none runs. For a name the served levels do not hold, or when none are served, the page
 * cannot tell, so it keeps the second reviewer: shown, sent, and required by Start.
 */
export const secondReviewerPart = (name: string, levels: ReviewLevel[]) => {
  const level = levelCalled(name, levels)
  return level === null ? 'signs off' : level.secondReviewer
}

/**
 * The level a choice already holds after the settings are asked again: kept while the served list
 * still offers it, so a pick the person made stands, and otherwise the preselected one. Empty when
 * nothing is served, so a start names no level and the server applies the saved default.
 */
export const levelKept = (held: string, configured: string | null | undefined, levels: ReviewLevel[]) =>
  offeredLevels(levels).some((level) => level.name === held) ? held : preselectedLevel(configured, levels)

/**
 * What the Settings dropdown lists for the stored default: the offered levels, plus the stored one
 * when it is a real level the pick does not offer yet, so the page shows what is saved rather than
 * its first option. A name that is no level at all falls back to Balanced, as the pick does.
 */
export const settingsLevelChoices = (stored: string | null | undefined, levels: ReviewLevel[]) => {
  const known = levelCalled(stored, levels)
  const offered = offeredLevels(levels).map((level) => ({ value: level.name, label: level.name }))
  if (known === null || known.offered) {
    return { value: preselectedLevel(stored, levels), options: offered }
  }
  return {
    value: known.name,
    options: [...offered, { value: known.name, label: `${known.name} (not offered yet)` }],
  }
}
