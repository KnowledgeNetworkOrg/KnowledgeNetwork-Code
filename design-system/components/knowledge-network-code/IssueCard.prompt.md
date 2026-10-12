One-line: a card on the board — number, state, status (run chip or "blocked"), title, priority, size, and for a run its strip and one line.

```jsx
<IssueCard number={210} title="Show a run’s cost beside its steps" priority="P1" size="S"
  run={{ state: 'running', steps, line: 'claude: implementing', startedAt }} onClick={grow} onOpen={growAndOpen} />
<IssueCard number={205} title="…" blocked relation="waits" />
```

- **Balanced face (C2)**, the owner's pick. Labels, people, comments and cost live in the popup.
- **Needs answer is tinted amber** (owner 2026-10-09, option C of `ideas/needs-answer-attention-rig.html`; replaces 2026-10-04's "no coloured edge for needs you"): a card whose run is `asks` draws its whole face acorn-50 with an acorn-200 edge, and every acorn chip on it (needs answer, priority) turns white by itself (`CARD_ASKS`, `CardTint`). Only needs answer; ready to judge and failed stay white. It lasts while the run is in that state. The card does it from `run`; pass nothing new. The grown card keeps the tint.
- **Blocking while a card is selected, with no words** (owner 2026-10-04): a waiting card is greyed with a dashed edge and the blocked pill; a blocker stays as it is; unrelated cards fade to 0.22. The host's arrows say who blocks whom.
- **The blocked pill is outlined**, not filled, so it stays quiet: it asks nothing of you.
- **Size is spelt out** (owner 2026-10-04): pass GitHub's "S" / "M" / "L"; the chip says "small" / "medium" / "large" (`SIZE_WORD`). Same in the grown card and the popup, through `CardChip`.
- **A status dot before the number, as a traffic light** (owner 2026-10-04): green = going (running), amber = your turn (needs answer, ready to judge), red = stopped (failed, blocked), hollow ring = not started. The pill beside it says exactly which (`STATUS_GROUP`). The card picks it from `run` / `blocked`; the caller passes nothing new.
- **Priority and size are the footer** (owner 2026-10-04): always the card's last row, below the run's strip and line, so the top of every card reads number, status, title.
- **No middle dots on the card** (owner 2026-10-04): `run.line` is words: who, then what, "claude: implementing" (`STEP_VERB` has each step's word), and the clock sits at the line's right end, not joined with " · ".
- **Blocked is a status, not a count** (owner 2026-10-04): `blocked` puts a stop sign and "blocked" where a run's chip sits, so it reads as "cannot be run". No "blocked by 2", no "blocks 2" on the face; the grown card lists which.
- **A done blocker** is just `unrelated` (owner 2026-10-04): it fades with the rest, no arrow, and it does not make a card `blocked`. The grown card still lists it, struck through.
- **The run line stops at 2 lines** (`RUN_LINE_MAX`) and ends in …; the whole text is its tooltip and is in the grown card.
- **A running card ticks.** Pass `startedAt` and the line ends in a live clock (`RunClock`, m:ss); pass `lastActivityAt` and after 3 minutes of nothing the sweep stops, the clock freezes, and it says "quiet for 6m" in acorn. So motion always means "working right now".
- **Its text can be selected**: a click that ends a selection inside the card does not open it; keys still do. Chips (priority, size, labels, the run's state, blocked) are tags and are skipped by a selection.
- **A double-click opens it** (owner 2026-10-09): pass `onOpen`, the same open as the grown card's, and make it leave the card grown. It fires once, only for the card the double-click began on; double-clicking no longer selects a word on a card.
- **Pass `repository` exactly as the grown card gets it** (owner 2026-10-12): the `RepoLabels` label on a board of several repositories, nothing on a board of one. Nothing is drawn from it; it tells a double-click which card it began on, so two repositories' #12 never open each other.
- **`LabelChip`** (owner 2026-10-12): a GitHub label as a chip in its own colour, the GitHub colour snapped to the nearest ring hue (`LabelPaint`); a grey stays neutral; a bare name gets a hue from the name. The board face draws no labels; `GrownCard` and `CardWhere` draw this themselves. Replaces in the app: the neutral `CardChip` label chips in `GrownCard.tsx` and `CardPopup.tsx`.
- **The card itself lights on hover** when it has `onClick` (owner 2026-10-04): face one shade, edge darker, nothing moves. Pass `onClick` and it comes for free.
- **The card uses the system's buttons** (owner 2026-10-04): text actions are `PillButton`s in lower case (quiet / primary / danger), corner marks are `IconButton`s at 24px. `CardButton` and `CardSquare` are deprecated forwards. `CardLink` (change…). The grown card and the popup header use them; pass `CardButton`s into the popup's footer too.
- **A selected card is raised**: a bark ring, a soft halo and `--lift-2` (`CARD_SELECTED.shadow`; owner 2026-10-05), never pond: pond means running in this app.
- **While a filter is on** (owner 2026-10-04, option B): pass `filter={{ query }}` to every card. Matches keep full strength with their matching words highlighted; misses fade to 0.22. No ring. Pass `hit` when the filter matches more than the title.
- **Long titles stop at 3 lines** with … (`TITLE_LINE_MAX`); hover a cut title for the whole of it (owner 2026-10-04).
- **A filter that matches nothing** gets `NoMatchNote` above the board: “No cards match …” and clear filter. Shown only when the filter is on and nothing matches.
- **`saving`** (owner 2026-10-04): "saving…" at the footer's right while GitHub confirms a move; full strength, never faded.
- **A done card is quieter and compact** (owner 2026-10-04, option B3 of `ideas/card-state-wash-rig.html`): pass `done` when the ISSUE IS CLOSED on GitHub, wherever the card sits. Never decide it from a column's name: columns can be renamed or missing. On the board: hollow dot, number, a one-line title in the softer ink, no chips. Grown and opened it is a full card in the same quiet ink (`GrownCard done`, `CardPopup done`, `CardChip quiet`), so its colours never change between sizes. No tint: green means going.
- **A blocker reopened mid-run** (owner 2026-10-04): pass `reopened={[77]}` with the run; one acorn line, "#77 reopened while this ran." The run keeps going.
- **Roving focus**: pass `tabIndex` 0 to one card and -1 to the rest; arrows move between cards (`CardFocusMove`).
- **No Run button on the face.** A run starts from the grown card or the popup.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the card markup in
`BoardPage.tsx` (`IssueCard`-like `<div>` per item) and the run card in `RunsPage.tsx`, which
merge into this one face.

**Hosted by:** designed ahead of the app — the redesigned single board
(`ideas/kn-code-redesign.html`, sections 1 and 4). `BoardPage.tsx` read for context at
`e544d81`.
