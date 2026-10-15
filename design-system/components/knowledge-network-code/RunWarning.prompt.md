One-line: cancelling, discarding or merging a run asks first, in the system's own warning dialog.

```jsx
const [asking, setAsking] = useState(null) // { act, run }
<PillButton tone="danger" onClick={() => setAsking({ act: 'discard', run })}>discard</PillButton>
{asking ? <RunWarning act={asking.act} pr={asking.run.pullRequestNumber} branch={asking.run.branch}
  backTo={asking.run.itemId ? asking.run.startedFromStatus : null} heldByOtherRun={cardHeldByOtherRun(asking.run, runs)}
  onConfirm={() => { const r = asking.run; setAsking(null); void discard(r) }}
  onCancel={() => setAsking(null)} /> : null}
```

- **Never `window.confirm`** for cancel, discard or merge (owner 2026-10-15). Press opens the warning; the act is sent only from `onConfirm`.
- **Pass facts, not words.** `RunWarningWords(act, facts)` writes the title, the body and both buttons, so the board, the grown card and the popup ask alike.
- **Cancel's `state`**: 'queued', 'working', 'waiting' (at a person's step), 'idle' (paused or between steps).
- **Focus starts on "keep the run"** ("not yet" for a merge), so Enter and Esc change nothing.
- **Inside the popup**: its keys and scrim clicks stop at the warning, so only the warning closes. Close the popup's sheet when it opens.
- Built on `WarningDialog` (`cancelDefault`), at z 80, above the popup (40) and the header (41).

---

**Replaces in the app:** the three `window.confirm` calls — `pages/BoardPage.tsx` (cancel, with `cancelQuestion`), `components/OpenedCard.tsx` (discard, with `discardSentence`), `components/mergePullRequest.ts` (merge) — and the two wording functions in `api/runs.ts`.

**Hosted by:** the board (`BoardPage.tsx`: the grown card's cancel and merge) and the card popup (`OpenedCard.tsx`: its footer's cancel, discard and merge), read at `39faa37`. The popup is portaled to the body at z 40 with its own Escape capture and scrim click; the warning sits above it and keeps its events to itself.
