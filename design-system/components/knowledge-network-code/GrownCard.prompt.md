One-line: a card, clicked — it grows in its column and shows its run, what blocks it, or a ▶ Run.

```jsx
<GrownCard number={210} title="…" run={{ state: 'running', steps, now: { title: 'claude: implementing', lines } }} onOpen={open} onShrink={shrink} onStop={stop} />
<GrownCard number={78} title="…" waitsOn={[{ number: 77, title: '…', where: 'Backlog' }, { number: 199, title: '…', state: 'done' }]} blocks={[…]} />
<GrownCard number={41} title="…" startWith={{ agent: 'claude', reviewer: 'opencode' }} onRun={run} onChange={openSheet} />
```

- **A running card's clock** ticks beside its "now" line, and its mini pipeline stops pulsing once the run goes quiet (same rule as `IssueCard`).
- **Minimize, then maximize** (owner 2026-10-06, replacing open and ✕): top right, in Windows' order. Minimize (one line, `MinimizeMark`, `onShrink`) goes back to the face; maximize (one square, `MaximizeMark`, `onOpen`) is the one way to open. No ✕. No Open button at the foot (owner 2026-10-04).
- **Taller, never wider.** The columns never move.
- **Selected is raised**: a bark ring, a soft halo and `--lift-2` (`CARD_SELECTED.shadow`; owner 2026-10-05), not pond: pond means running here.
- **Done** (owner 2026-10-04) means the issue is CLOSED on GitHub, never a column name: `done={{ line: 'Merged as PR #231, closed 3 days ago.', prUrl, prLabel: 'PR #231' }}`: quiet ink and chips, a grey "done" chip, one line and the PR link; no buttons. Add `total: '2 runs, $0.43 in total.'` (every run, not just the last). Closed as not planned: `label: 'not planned'`, line "Closed as not planned, 3 days ago.", no link.
- **One grown card at a time** (owner 2026-10-04): clicking another card grows it and shrinks this one in the same click. Minimize and Esc shrink it too. Keep ONE grown number in the host, not a set.
- **System buttons**: `PillButton` for stop run / ▶ run (lower case), `IconButton` at 24px for minimize and maximize; both marks are drawn at the same 1.25px stroke in a 10px box.
- **Three bodies, by the props:** a run (mini `Pipeline`, what it is doing now); blocked (lists, Run locked with "Unlocks when #77 and #204 are done"); neither (who will run it, ▶ Run).
- **A done blocker** is struck through and does not lock Run; the blocked mark counts only what is left ("1 of 2 in review").
- **One of the two places a run starts** (the other is `CardPopup`'s footer). Undo for 5 seconds afterwards is the host's.
- **Where it lives** (owner 2026-10-05, option B): `issueUrl` draws "GitHub ↗" at the foot's left, beside ▶ run or stop run; pass `repository` only when the board spans several, taken from `RepoLabels(allRepos)[repo]` (the name alone, "owner/name" only where two names clash; owner 2026-10-05), and the link reads it instead. A done card whose `done.prUrl` equals `issueUrl` draws no foot link: the done body already links that page. No assignees. No pill of the host's own under the card.
- **Assignees** (owner 2026-10-05): pass `assignees`; a row of GitHub avatars in the top row, before minimize and maximize, no text; the login is each one's tooltip. Only here and in the popup; never on the board face.
- **No handler, no button** (owner 2026-10-05): minimize, maximize, stop run, ▶ run and Change… show only when their handler is passed. Run again, retry and discard are the popup's.
- **A draft** (no issue yet): leave `number` out and it prints "draft".

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the run panel that
opens inside a card's footer in `BoardPage.tsx` (`Role`, the Start button), and the run card's
step list in `RunsPage.tsx`.

**Hosted by:** designed ahead of the app — the redesigned board
(`ideas/kn-code-redesign.html`, sections 2 and 4). No host screen yet.
