import type { ReactNode, RefObject } from 'react'

/**
 * The bell and its "Needs you" list (owner 2026-10-05, `ideas/kn-code-redesign.html` section 1):
 * every card whose run asks you something, is ready for your verdict, or failed, each with one
 * sentence. Nothing else goes in it.
 *
 * WHAT THE HOST MUST DO
 * - PASS `items={NeedsYouItems(runs)}` with the runs the shell already polls (`useRuns`). That is
 *   the whole job: a run carries its card (`repository`, `cardNumber`, `cardTitle`, `itemId`), so
 *   the header needs no board. If the shell can reach the boards' cards, pass them second
 *   (`NeedsYouItems(runs, cards)`): an entry then drops when its card is closed or merged.
 *   Never decide which runs need you, which run is a card's, when it started waiting, or word the
 *   sentence, yourself.
 * - NO EVENT FEED IS NEEDED (2026-10-05): everything is worked out from the polled runs. The list
 *   is as fresh as the poll; the count is "needs you now", not "unread", so there is nothing to
 *   mark as seen and nothing to store.
 * - PLACE `NeedsYou` at the right of the app header, DIRECTLY before ⚙, 2px apart, the settings
 *   button a 34px box centred like the bell (`NEEDS_YOU_METRICS.button`), holding a DRAWN icon
 *   (lucide `Settings`, as today), never a font glyph. Draw it at 18, the bell's size, not today's
 *   17: at 17 it reads smaller than the bell beside it (owner 2026-10-05). Nothing in the header may clip
 *   it (`overflow: hidden`); the list hangs below the header, over the board, at
 *   `NEEDS_YOU_METRICS.z`.
 * - `onPick(item)`: open that card. Once the card popup exists (KC-010), open `CardPopup` on its
 *   current step; until then, grow it on the board, then call `CardIntoView` (`BoardFrame.d.ts`)
 *   on its element after that render, so the card picked is the card on screen. The list has closed
 *   itself before `onPick` runs.
 */
export type NeedsYouKindName = 'asks' | 'ready' | 'failed'
export interface NeedsYouItem {
  key: string | number
  kind: NeedsYouKindName
  number?: number | null
  title: ReactNode
  /** one sentence, cut at two lines in the list */
  summary?: ReactNode
  /** epoch ms */
  at?: number
}
/** the bell and its list together: opens on click, closes on Esc, a click elsewhere, or a pick.
 *  Opening moves focus to the first entry; ↑ ↓ Home End move between entries, Enter picks. Add no
 *  key handling of your own */
export function NeedsYou(props: { items: (NeedsYouItem | null)[]; now?: number; onPick?: (item: NeedsYouItem) => void }): JSX.Element
/** the button alone: pressed while open; an acorn count only when something needs you, a 16px
 *  circle for one digit, a pill for more */
export function BellButton(props: { count?: number; open?: boolean; onClick?: () => void; buttonRef?: RefObject<HTMLButtonElement> }): JSX.Element
/** the list alone, for a host that anchors it itself. Newest first; its sort button flips to
 *  oldest first (held in the list, not remembered). Says so when empty */
export function NeedsYouList(props: { items: (NeedsYouItem | null)[]; now?: number; onPick?: (item: NeedsYouItem) => void; style?: Record<string, string | number> }): JSX.Element
/** the drawn sort mark, 12px: lines and an arrow, down for newest first, up for oldest */
export function SortMark(props?: { newest?: boolean }): JSX.Element
/** 3 — the top padding that drops a figure's ink onto a small flex-centred pill's centre. Padding
 *  moves flex-centred content by half, so 3px moves the ink 1.5px. DERIVED from a measurement of
 *  Nunito's ink box at 10–11px; re-measure if the UI font changes */
export const DIGIT_DROP: number
/** the drawn bell, 18px */
export function BellMark(props?: { size?: number }): JSX.Element
/** the app's run → 'asks' | 'ready' | 'failed' | null, through `CardRunState` */
export function NeedsYouKind(run: unknown): NeedsYouKindName | null
/** the app's card (`itemId`, `number`, `title`, `state`) and run → an entry, or null when the run
 *  needs nobody or the card is CLOSED / MERGED. Asks: the paused step's `detail`. Ready: "Pull
 *  request #N is open and waiting for your verdict." Failed: the failed step's `detail`, else "It
 *  stopped at <step>." Interrupted: the cut step's `detail`, else "It was cut off at <step>; retry
 *  carries on from there." `at` defaults to `NeedsYouSince(run)` */
export function NeedsYouEntry(card: unknown, run: unknown, at?: number): NeedsYouItem | null
/** when the run started needing you, from its own times: asks → the person's step's `startedAt`;
 *  ready / failed → `finishedAt`, else the last step's; else `startedAt`. Epoch ms */
export function NeedsYouSince(run: unknown): number | undefined
/** the runs the shell polls (and, optionally, every `BoardCard` read) → the list's items, one per
 *  card at most, from the run `CardRunOf` picks */
export function NeedsYouItems(runs: unknown[], cards?: unknown[]): NeedsYouItem[]
/** how long it has waited: "now", "4m", "2h", "3d" */
export function WaitingFor(at: number | undefined, now: number): string
/** the run states that need a person: asks, ready, failed. The filter row's "needs me" reads it */
export const NEEDS_YOU_STATES: string[]
/** `button` 34, `panel` 460, `maxH` 520, `z` 40 — all CHOSEN */
export const NEEDS_YOU_METRICS: { button: number; panel: number; maxH: number; z: number }
