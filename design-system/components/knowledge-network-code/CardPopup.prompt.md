One-line: the card opened — one popup over the board with header, pipeline, the selected stop's detail, a short side column and the state's buttons.

```jsx
<CardPopup number={210} state={<RunChip state="running" />} title="…" chips={…} meta={<CardMeta facts={[{ label: 'cost so far', value: '$0.28' }]} />}
  pipeline={<Pipeline steps={steps} selected={sel} onSelect={setSel} />} aside={…}
  footer={<Button kind="stop">Stop run</Button>} onShrink={backToGrown}>{detailOf(sel)}</CardPopup>
```

- **Header** (owner 2026-10-04): row 1 is the title, `RunPicker` ("run 2 of 2", from two runs) and ✕. Row 2 is one quiet line: the traffic-light dot (`status`, the same `StatusDot` as the board card), number, state, chips, then `CardMeta` with ONLY the run's total ("$0.28 cost so far"; "$0.31 cost" once ended). Not the agents: each step names its own. **"GitHub ↗"** (`issueUrl`, new tab) is at the footer's left: a link, underlined on hover, never a pill (it leaves the app). Never middle dots.
- **Wide** (owner 2026-10-06): never wider than `CARD_POPUP_MAX_WIDTH` (920px: the popup's width is the reading width, so the body's text fills its column to the divider); in a wider box it centres itself and the dimmed board shows either side. Automatic: the host still gives it the whole inset box and adds no cap of its own.
- **Narrow** (owner 2026-10-04): under `CARD_POPUP_STACK_AT` (720px) the side column moves under the body and both scroll as one. Automatic.
- **A done card** (owner 2026-10-04): `done`, `status="done"`, `RunChip state="done"`, `CardChip quiet`: the same quiet ink as the board and grown card, never a tint. Footer: only a quiet "reopen" (plus "GitHub ↗"); the step chart shows the last run, read-only, every stop with its full `StepDetail` (facts, result, events), and `RunPicker` still opens the earlier runs.
- **A done card's steps on any computer** (owner 2026-10-06): when this computer has no record of the run, build the stops from the pull request's run block (`kn-code-run v1`): name, key, state, round, who, one sentence. Facts are agent and model only; time and cost stay on the computer that ran it, so leave them out. With the record, use the record. No block: the card stop alone, nothing said.
- **An older run is read-only**: pass `viewing` and its steps; a banner says which run, with a ✕ back to the latest run, and the footer's buttons are hidden.
- **One popup per card, in every state.** Only the contents and buttons change; the regions never move.
- **The card is the pipeline's first stop**, so the side column stays short. **With no run**, the steps ▶ start would run follow it, greyed (owner 2026-10-06; `Pipeline`'s host rule). A step that has not started cannot be clicked, in any state.
- **Footer by state:** no run → the "Run with …" line directly before Change…, then ▶ Start, all at the right ("GitHub ↗" alone takes the spare room; give the line no auto margin); asks → Stop run only (the answer box and its Send live in the body's `StepDetail`, owner 2026-10-04); ready → Merge / Run again / Discard; failed → Retry from a step / Discard.
- **What GitHub says about the issue** (owner 2026-10-06): pass `CardWhere` the card's `status` (its board column), `opened` (`{ by, at }`: the author's login and GitHub's raw `createdAt`; the component words it, "cookc, 5 Oct, 14:20"), `labels` and `comments` (`{ count }`). One line each, label then value; labels are chips with no label word; comments is the count alone (owner 2026-10-12), zero says "none". `latestBy`/`latestWhen` are no longer drawn: stop passing them. The repository name links to the repository; there is NO issue link in the side column (the footer's "GitHub ↗" opens the issue).
- **The side column holds only what the app knows** (owner 2026-10-06): `CardWhere` and facts the app has. Never a section of the issue's text: no "Done when" checklist, no summary. The text stays whole in the card stop.
- **The body and the side column scroll separately**, each in the system's `PaneScroller` (owner 2026-10-04); the header, pipeline and footer stay put.
- **The body (`children`) is a `StepDetail`** for the selected step, or for the card stop the issue text (`CardBody`) followed by its comments (`CardComments`, owner 2026-10-12): `<><CardBody markdown={…} repository={…} /><CardComments comments={…} repository={…} issueUrl={…} /></>`. Replaces in the app: nothing; until now the popup only counted the comments.
- **`sheet`** rises over the body from the footer — the agent and reviewer choice.
- **One way back** (owner 2026-10-04): the ✕ close button, Esc and a scrim click all call `onShrink` and go back to the grown card. One button, not a restore and a close. `onClose` is deprecated; pass `onShrink`.
- **It owns its keyboard** (owner 2026-10-04): focus moves in on mount, Tab stays inside, Esc goes back, focus returns on unmount. Do not add a second Esc handler or focus trap.
- **The host** positions it (`CARD_POPUP_INSET`) and draws the `--scrim`.
- **Where it lives** (owner 2026-10-05, reworked 2026-10-06): put `<CardWhere repository="KnowledgeNetworkOrg/KnowledgeNetwork-Code" assignees={…} status="In progress" labels={…} comments={…} />` at the top of `aside`: the full repository name always, as a link to the repository. No issue link here; the footer has it.
- **Assignees** (owner 2026-10-05): pass `assignees` to `CardWhere`; it adds a row of avatars under the issue link, no text.
- **Labels in colour** (owner 2026-10-12): pass `CardWhere` the labels as GitHub's `{ name, color }`; each draws as a `LabelChip` in its GitHub colour snapped to the ring. Replaces in the app: the neutral `CardChip tone="plain"` label chips in `CardPopup.tsx`'s `CardWhere`.
- **A card that is its own pull request** (owner 2026-10-05): pass `prUrl` on every done card; when it equals `issueUrl` the footer's "GitHub ↗" is left out, because the done body already links that page. The component compares, not the host.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — nothing one-to-one: it
takes over the run card's step list, controls and transcript from `RunsPage.tsx`, and the run
panel from `BoardPage.tsx`'s card footer.

**Hosted by:** designed ahead of the app — the redesigned board
(`ideas/kn-code-redesign.html`, sections 3 and 6). No host screen yet.
