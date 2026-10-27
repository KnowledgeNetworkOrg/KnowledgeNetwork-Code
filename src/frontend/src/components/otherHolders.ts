/**
 * The holders of a card who are not the signed-in person, ignoring case as GitHub does.
 * An unreadable login leaves every holder as somebody else.
 */
export function otherHolders(assignees: string[], login: string | null): string[] {
  if (login === null) return [...assignees]

  return assignees.filter((assignee) => assignee.toLowerCase() !== login.toLowerCase())
}
