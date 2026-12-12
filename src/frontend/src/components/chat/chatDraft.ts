/** The draft after the starter changes: what the person typed is never replaced. */
export const nextDraft = (
  draft: string,
  oldStarter: string | null,
  newStarter: string | null,
): string => (draft === (oldStarter ?? '') ? (newStarter ?? '') : draft)

/** Whether a key press sends, rather than letting the browser make a new line. */
export function keyAction({
  key,
  shiftKey,
  isComposing,
}: {
  key: string
  shiftKey: boolean
  isComposing: boolean
}): 'send' | 'none' {
  return key === 'Enter' && !shiftKey && !isComposing ? 'send' : 'none'
}

/** Whether a scrolled box is close enough to its end to keep following new text. */
export const isNearBottom = (
  { scrollTop, clientHeight, scrollHeight }: { scrollTop: number; clientHeight: number; scrollHeight: number },
  slack = 24,
): boolean => scrollTop + clientHeight >= scrollHeight - slack
