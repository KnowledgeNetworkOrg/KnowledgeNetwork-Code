One-line: the popup's body for the selected step — facts, a raised "now" sentence while running, the step's result, then its events newest first.

```jsx
<StepDetail name="implementation" state="running"
  facts={[{ label: 'agent', value: 'claude' }, { label: 'model', value: 'opus' }, { label: 'time', value: '14:32' }, { label: 'cost so far', value: '$0.21' }]}
  now={{ sentence: 'Fixing the 2 failing tests', sub: 'editing src/runs/cost.ts, 1 minute ago' }}
  events={events /* oldest first */} />
```

- **Now first** (owner 2026-10-04, option B): one plain sentence on a raised white card with a green live dot, only while running or paused. Without `now`, the latest event stands in.
- **Events on the paper, newest first**, the last 3 (`STEP_DETAIL_SHOWN`), then "Show all N events". Never a grey box: that read as "ignore this".
- **An event can open** (owner 2026-10-04): give it `detail: { note?, lines?, diff? }` and the row becomes a button with a caret; its detail opens in place beneath it, one at a time, scrolling past 240px (`STEP_EVENT_DETAIL_MAX`). Test output for "ran", the diff for "edited" (lines keep their "+"/"-"), the first lines for "created".
- **An answer box only when the step needs an answer** (owner 2026-10-04, option A): pass `ask={{ question, context, who, onSend }}` with `state="asks"`. The "now" card shows the question with an amber dot and a box with Send answer. No box while a step runs. `onSend` posts the answer as a comment on the issue, hands it to the agent and resumes; then append a `you answered` event. No Send in the popup footer for this state.
- **A failed step** (owner 2026-10-04): pass `failure={{ sentence, where, lines, cause }}` with `state="failed"`. "What went wrong" replaces "now": a red dot, a plain sentence, where it happened, the raw error lines, and a likely cause only when known. Footer: discard, ▶ retry <step>, and retry from an earlier step… when it is not the first.
- **A finished step's product goes in `children`**: the plan, the verdict, the files, the failed checks.
- **Words, not dots** in every field.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the transcript block in
`RunsPage.tsx`'s run card (`StepTranscript`).

**Hosted by:** designed ahead of the app — the body of `CardPopup` (`ideas/popup-body-rig.html`,
option B). No host screen yet.
