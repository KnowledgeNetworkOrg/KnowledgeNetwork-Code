/**
 * Whether a chat on this agent is sent an effort level.
 *
 * The page names the one agent by its own name here, and only here. The agents listing cannot
 * tell: opencode reports its configured variant as its one effort.
 */
export function chatTakesEffort(agent: string | null | undefined): boolean {
  return (agent ?? '').trim().toLowerCase() === 'claude'
}
