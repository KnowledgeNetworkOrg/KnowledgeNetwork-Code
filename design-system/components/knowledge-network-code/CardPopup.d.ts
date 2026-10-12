import type { ReactNode } from 'react'

/**
 * The card, opened (the grown card's open pill, or a double-click on a card): one popup per card over the dimmed board. Its regions never move,
 * whatever state the card is in — header, `pipeline`, the selected stop's detail (`children`)
 * beside `aside`, an optional `sheet` rising from the footer, and the `footer`'s buttons.
 *
 * WHAT THE HOST MUST DO
 * - Place it over the board with `--scrim` behind it, at `CARD_POPUP_INSET` from the board
 *   area's edges. The popup fills the box it is given, up to `CARD_POPUP_MAX_WIDTH` (920px) wide;
 *   in a wider box it centres itself. Do NOT cap or centre it yourself, and do not widen it with
 *   `style` (owner 2026-10-06: full width on a wide screen left the body's text in a field of white).
 * - THE POPUP OWNS ITS KEYBOARD (owner 2026-10-04): focus moves into it on open, Tab and Shift+Tab
 *   stay inside it, Esc calls `onShrink`, and on close focus returns to what had it before. The
 *   host must NOT add its own Esc handler (it would fire twice) or trap focus a second time. Mount
 *   it when it opens and unmount it when it closes: focus is taken on MOUNT, not on a prop.
 * - There is ONE way back, and three ways to take it: the ✕ close button, Esc, and a scrim click all
 *   call `onShrink` and return to the GROWN card, not the face (owner 2026-10-04: the restore mark
 *   became a ✕; still one button, not two). From the grown card, its minimize shrinks to the face.
 * - Pick the selected stop (current step, or the card when there is no run) and keep it.
 * - A CARD WITH NO RUN STILL GETS A FULL PIPELINE (owner 2026-10-06): the steps ▶ start would run,
 *   greyed, from the workflow and the current settings (`Pipeline`'s host rule). They cannot be
 *   clicked (owner 2026-10-06): the card stop stays selected until the run starts.
 * - Put the footer's buttons by STATE, the same every time: no run → "Run with … ", Change…,
 *   ▶ Start; needs answer → Stop the run, Send and carry on; ready → Discard, Run again, Merge;
 *   failed → Discard, Retry from <step>; DONE (the issue is closed) → a quiet "reopen" (owner 2026-10-04),
 *   which reopens the issue on GitHub and moves the card back out of the done role, and "archive"
 *   where the app already offers it (kept so a port removes nothing); the step chart shows the last run, read-only. Starting lives HERE, not in a pane, so it is reachable
 *   from every stop.
 * - A DONE CARD'S STEPS COME FROM ITS PULL REQUEST WHEN THIS COMPUTER HAS NO RECORD (owner
 *   2026-10-06): another computer, or a run merged with the app's own button (which deletes the
 *   record), still draws the same pipeline. Read the run block (`kn-code-run v1`, an HTML comment
 *   the app writes at the end of the pull request's description) and build one stop per step from
 *   it: `name`, `key`, `state`, `round` as recorded, `detail` = who did it. The selected step's
 *   `StepDetail` shows the step's sentence as its result, with `agent` and `model` facts only —
 *   time and cost are NOT in the block (owner: they stay on the computer that ran it), so leave
 *   those facts out rather than drawing them empty. The delivery stop shows the block's review
 *   verdict and assumptions. When this computer HAS the record, use the record: it adds time,
 *   cost and events. No block, or a version you do not read: the card stop alone, and say nothing.
 *   A failed run has no pull request, so `RunPicker` lists only what this computer knows plus the
 *   pull request's run (owner 2026-10-06: run history may differ between computers, for now).
 * - THE SIDE COLUMN HOLDS ONLY WHAT THE APP KNOWS (owner 2026-10-06): `CardWhere` (the repository,
 *   the issue link, the assignees) and facts the app itself has. NEVER a section of the issue's text
 *   (no "Done when" checklist, no summary): the issue's author decides what its sections are called
 *   and how they are written, so the text stays whole in the card stop.
 */
export interface CardPopupProps {
  /** leave out (or null) for a DRAFT: "draft" where the number goes (`CardNumber`) */
  number?: number | null
  /** the traffic-light dot before the number, the same as the board card's (owner 2026-10-04): pass
   *  the run state ('running', 'asks', 'ready', 'failed', 'none') or 'blocked'; `StatusDot` maps it */
  status?: string
  /** the issue is closed (owner 2026-10-04, B3): the title takes the softer ink. Pass with
   *  `status="done"`, a `RunChip state="done"` and `CardChip quiet`s, so the popup matches the card */
  done?: boolean
  /** a `RunChip` */
  state?: ReactNode
  title: ReactNode
  /** priority and size `Chip`s. They never wrap */
  chips?: ReactNode
  /** THE RUN'S TOTAL, one fact (owner 2026-10-04): "$0.28 cost so far" while it runs, "$0.31 cost"
   *  once it ended. NOT the agents: every step already names its own agent, and saying it again in
   *  the header read as a duplicate. NO middle dots */
  meta?: ReactNode
  /** a `RunPicker`, from the card's second run, in EVERY state including done (owner 2026-10-04:
   *  a closed card's history is still worth reading). Picking an older run is the host's: pass its steps
   *  to `pipeline` and set `viewing` */
  runs?: ReactNode
  /** the GitHub issue's URL: draws "GitHub ↗" at the FOOTER's left (owner 2026-10-04: the one word), opening a new tab. It
   *  stays while an old run hides the buttons (owner 2026-10-04). It takes the footer's spare room
   *  itself, so EVERYTHING in `footer` sits together at the right: the no-run "Run with …" line goes
   *  directly before Change…, with no auto margin of its own (owner 2026-10-06: a second auto margin
   *  split the room and floated the line into the middle) */
  issueUrl?: string
  /** a done card's pull request URL (the one its done body links). When it EQUALS `issueUrl` (the card
   *  is itself a merged pull request) the footer's "GitHub ↗" is left out, so the page is linked once
   *  (owner 2026-10-05, on KC-010's question). Pass it on every done card; the component compares */
  prUrl?: string
  /** while an OLDER run is shown: a banner ("You are looking at run 1, which failed yesterday.")
   *  with a ✕ that calls `onLatest` (back to the latest run), and the footer's buttons are hidden,
   *  because an old run is read-only */
  viewing?: { label: ReactNode; onLatest?: () => void }
  /** a `Pipeline` */
  pipeline?: ReactNode
  /** the selected stop's detail */
  children?: ReactNode
  /** the 280px side column */
  aside?: ReactNode
  footer?: ReactNode
  /** a layer over the body, above the footer (the agent and reviewer choice) */
  sheet?: ReactNode
  /** back to the grown card: the ✕. Esc and the scrim should call it too */
  onShrink?: () => void
  /** @deprecated pass `onShrink` (owner 2026-10-04: one way back). If only
   *  this is given, the ✕ calls it, so wire it to go back to the GROWN card */
  onClose?: () => void
  style?: Record<string, string | number>
}
/** The footer's buttons: pass the system's `PillButton`s, lower case — `primary` for the one move
 *  forward ("▶ start", "merge PR #239"), `danger` for "stop run" and "discard", `quiet` for the
 *  rest ("change…", "run again"). The ✕ is an `IconButton` at `glyphSize={10}` (owner 2026-10-04). */
export function CardPopup(props: CardPopupProps): JSX.Element
/** the side column's "on GitHub" block (owner 2026-10-05, reworked 2026-10-06): the repository's FULL
 *  name ("owner/name", always, even on a one-repository board; the owner on its own line) as a LINK
 *  TO THE REPOSITORY. NO link to the issue (owner 2026-10-06: the footer's "GitHub ↗" opens it; more
 *  links to the same page were noise). `assignees` adds a row of avatars, no text. Then what GitHub
 *  says about the issue, one line each, label then value: status, opened, comments (the count only), then the labels as chips.
 *  Put it at the top of `aside` */
export function CardWhere(props: {
  repository?: string; assignees?: string[]
  /** accepted and NOT drawn since 2026-10-06 (owner): the footer links the issue */
  number?: number | null
  /** accepted and NOT drawn since 2026-10-06 (owner): the footer links the issue */
  issueUrl?: string
  /** the card's board column, as the board names it ("In progress"), labelled "status" (owner
   *  2026-10-06). Pass it always; the board query already reads it */
  status?: string
  /** @deprecated pass `status` (same value; renamed 2026-10-06, the label reads "status") */
  column?: string
  /** the issue's labels as GitHub has them, `{ name, color }`. Each draws in its GitHub colour snapped
   *  to the ring (`LabelChip`, owner 2026-10-12); a bare name takes a hue from the name. Empty draws no row */
  labels?: Array<string | { name: string; color?: string | null }>
  /** the issue's comments: `count` alone, drawn as the number ("3"; 0 says "none"). Not a link.
   *  Leave the whole prop out only while the comments have not loaded. `latestBy` and `latestWhen`
   *  are accepted and NOT drawn since 2026-10-12 (owner): the thread itself is `CardComments`, under
   *  the issue's text in the card stop, so who wrote last and when is read there. Stop passing them */
  comments?: { count: number; latestBy?: string; latestWhen?: ReactNode }
  /** who opened the issue and when (owner 2026-10-06): the author's login, and the moment as epoch ms
   *  or the ISO string GitHub gives. The component words it (`OpenedAt`): "cookc, 5 Oct, 14:20", in
   *  the reader's time zone. Pass the raw moment, never your own wording */
  opened?: { by?: string; at?: number | string }
}): JSX.Element
/** a moment as the side column words it: "5 Oct, 14:20" (local time; the year only when it is not
 *  this year). "" when unreadable. `now` is for tests */
export function OpenedAt(at: number | string | null | undefined, now?: number): string
/** the header's facts, VALUE FIRST so each reads as a phrase ("$0.28 cost so far"), no dots: `[{ label: 'cost so far', value: '$0.28' }]`. StepDetail's facts stay label first */
export function CardMeta(props: { facts: Array<{ label: string; value: ReactNode }> }): JSX.Element
/** "run 2 of 2 ▾": the card's runs, newest first, each `{ n, label, when?, cost? }` ("failed at
 *  check", "yesterday", "$0.19"). Nothing below two runs. The host keeps which one is shown */
export function RunPicker(props: { runs: Array<{ n: number; label: ReactNode; when?: ReactNode; cost?: ReactNode }>; current?: number; onPick?: (n: number) => void }): JSX.Element | null

/** 24 / 70 / 24 / 70 px from the board area. CHOSEN so the dimmed board shows on every side */
export const CARD_POPUP_INSET: { top: number; right: number; bottom: number; left: number }
/** 280px. CHOSEN narrow: the side column holds only short things */
export const CARD_POPUP_ASIDE: number
/** 920px — the popup's widest; past it, it centres in the host's box. CHOSEN (owner 2026-10-06,
 *  replacing 1200): the popup's width IS the reading width, so the body column is about 600px and
 *  its text fills it to the divider. Do not give the body's text a measure of its own. Height still
 *  fills the box */
export const CARD_POPUP_MAX_WIDTH: number
/** 720 — below this width the popup STACKS: the side column moves under the body and both scroll as
 *  one; the footer's buttons wrap. CHOSEN (owner 2026-10-04): under it the body beside a 280px column
 *  would be too narrow for a log line. The popup measures itself; the host does nothing, and must not
 *  pass a narrower `aside` instead */
export const CARD_POPUP_STACK_AT: number
