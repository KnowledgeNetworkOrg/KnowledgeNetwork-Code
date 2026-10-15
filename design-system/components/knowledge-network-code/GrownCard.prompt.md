One-line: a card, clicked — it grows in its column and shows its run, what blocks it, or a ▶ Run.

```jsx
<GrownCard number={210} title="…" run={{ state: 'running', steps, now: { title: 'claude: implementing', lines } }} onOpen={growAndOpen} onShrink={shrink} onStop={stop} />
<GrownCard number={78} title="…" waitsOn={[{ number: 77, title: '…', where: 'Backlog' }, { number: 199, title: '…', state: 'done' }]} blocks={[…]} />
<GrownCard number={41} title="…" startWith={{ agent: 'claude', reviewer: 'opencode' }} onRun={run} onChange={openSheet} />
```

- **A running card's clock** ticks beside its "now" line, and its mini pipeline stops pulsing once the run goes quiet (same rule as `IssueCard`).
- **Minimize at the top right, open at the bottom right** (owner 2026-10-09, replacing the maximize square): minimize (one line, `MinimizeMark`, `onShrink`) goes back to the face; a quiet "open" pill (`onOpen`) sits in the foot's right corner, after stop run or ▶ run, on every body. No ✕.
- **Click the card to shrink it, double-click to open it** (owner 2026-10-09): a click anywhere that is not a button, link or field shrinks it; a double-click opens it, here or on the face. Pass the same `onOpen` to every face's `IssueCard`, and make it leave the card grown (set the grown number, then open). Pass each face's `IssueCard repository` the same value as this card's `repository` (owner 2026-10-12): the double-click record is the repository and the number together.
- **Taller, never wider.** The columns never move.
- **Selected is raised**: a bark ring, a soft halo and `--lift-2` (`CARD_SELECTED.shadow`; owner 2026-10-05), not pond: pond means running here.
- **Needs answer stays amber when grown** (owner 2026-10-09): a run in `asks` keeps the board card's amber face (`CARD_ASKS.face`) under the selected ring, over the blocked grey too (a run's body wins), and its acorn chips white.
- **Done** (owner 2026-10-04) means the issue is CLOSED on GitHub, never a column name: `done={{ line: 'Merged as PR #231.', prUrl, prLabel: 'PR #231' }}`: quiet ink, quiet priority and size chips, labels in their own colours (owner 2026-10-15), a grey "done" chip, one line and the PR link; no buttons but open. Add `total: '2 runs, $0.43 in total.'` (every run, not just the last). Closed as not planned: `label: 'not planned'`, no line, no link. **A plain closed issue gets no line at all** (owner 2026-10-15): pass `done={{}}`; the old "Closed." fallback is gone, and never word the close date into the line, which would repeat on every card.
- **One grown card at a time** (owner 2026-10-04): clicking another card grows it and shrinks this one in the same click. Minimize, a click on the card and Esc shrink it too. Keep ONE grown number in the host, not a set.
- **System buttons**: `PillButton` for stop run / ▶ run / open (lower case), `IconButton` at 24px for minimize.
- **Three bodies, by the props:** a run (mini `Pipeline`, what it is doing now); blocked (lists, Run locked with "Unlocks when #77 and #204 are done"); neither (who will run it, ▶ Run).
- **A done blocker** is struck through and does not lock Run; the blocked mark counts only what is left ("1 of 2 in review").
- **One of the two places a run starts** (the other is `CardPopup`'s footer). Undo for 5 seconds afterwards is the host's.
- **Where it lives** (owner 2026-10-05, option B): `issueUrl` draws "GitHub ↗" at the foot's left, beside ▶ run or stop run; pass `repository` only when the board spans several, taken from `RepoLabels(allRepos)[repo]` (the name alone, "owner/name" only where two names clash; owner 2026-10-05), and the link reads it instead. A done card whose `done.prUrl` equals `issueUrl` draws no foot link: the done body already links that page. No assignees. No pill of the host's own under the card.
- **Labels wear their GitHub colours** (owner 2026-10-12): pass `labels` as GitHub's `{ name, color }`. Each is a `LabelChip`: the GitHub colour snapped to the nearest ring hue, a light wash with ink in the hue; a grey stays neutral; a bare name gets a hue from the name. **A done card keeps them in colour** (owner 2026-10-15, replacing the neutral labels of 2026-10-12): only priority and size go quiet. Never pass `quiet` to a label here.
- **Assignees** (owner 2026-10-05): pass `assignees`; a row of GitHub avatars in the top row, before minimize, no text; the login is each one's tooltip. Only here and in the popup; never on the board face. **At most three, then "+N"** (owner 2026-10-10, `ASSIGNEE_MAX`): the card caps them itself; pass the whole list.
- **Merge from the grown card** (owner 2026-10-09): a ready run (finished, pull request open) shows a primary "merge PR #239" in the foot, before open, when `onMerge` is passed. Pass the same merge as the popup's footer, its confirm included, and return its promise: while pending the pill reads "merging…" and is disabled. Stop run shows only while the run is going (running or needs answer).
- **No handler, no button** (owner 2026-10-05): minimize, open, stop run, merge, ▶ run and Change… show only when their handler is passed. Run again, retry and discard are the popup's.
- **A draft** (no issue yet): leave `number` out and it prints "draft".

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the run panel that
opens inside a card's footer in `BoardPage.tsx` (`Role`, the Start button), and the run card's
step list in `RunsPage.tsx`.

**Hosted by:** designed ahead of the app — the redesigned board
(`ideas/kn-code-redesign.html`, sections 2 and 4). No host screen yet.
