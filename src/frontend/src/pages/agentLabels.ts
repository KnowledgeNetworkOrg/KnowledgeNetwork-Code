/** The names the page shows for the agents the tool knows. */
export const AGENT_LABELS: Record<string, string> = {
  claude: 'Claude Code',
  opencode: 'opencode',
}

/** The label for an agent name, matched ignoring case; an unknown name reads as itself. */
export const labelOfAgent = (name: string) => {
  const known = Object.keys(AGENT_LABELS).find((key) => key.toLowerCase() === name.toLowerCase())

  return known === undefined ? name : AGENT_LABELS[known]
}
