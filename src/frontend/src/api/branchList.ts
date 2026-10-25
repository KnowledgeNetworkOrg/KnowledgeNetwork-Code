/**
 * The branch picker's list and keyboard choice, as plain functions.
 *
 * The page has no component tests, so the parts a keyboard reaches are kept here where Vitest can
 * check them with no page at all.
 */

/** The list to show for a text, the default branch first when its name contains the text. */
export const branchList = (
  text: string,
  defaultBranch: string | null,
  names: string[],
): string[] => {
  const query = text.trim().toLowerCase()
  const seen = new Set<string>()
  const matches: string[] = []

  for (const name of names) {
    if (seen.has(name)) continue
    seen.add(name)
    if (name.toLowerCase().includes(query)) matches.push(name)
  }

  if (defaultBranch !== null && !seen.has(defaultBranch) && defaultBranch.toLowerCase().includes(query)) {
    matches.unshift(defaultBranch)
  } else if (defaultBranch !== null) {
    const at = matches.indexOf(defaultBranch)
    if (at > 0) {
      matches.splice(at, 1)
      matches.unshift(defaultBranch)
    }
  }

  return matches
}

/** Where the highlighted row goes after a key, with -1 meaning nothing is highlighted. */
export const afterBranchKey = (index: number, key: string, length: number): number => {
  if (length === 0) return -1

  switch (key) {
    case 'ArrowDown':
      return index < 0 ? 0 : Math.min(index + 1, length - 1)
    case 'ArrowUp':
      return index <= 0 ? 0 : index - 1
    case 'Home':
      return 0
    case 'End':
      return length - 1
    default:
      return index
  }
}
