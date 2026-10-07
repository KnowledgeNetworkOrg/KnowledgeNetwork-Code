One-line: the small floating notice after ▶ run — one line, an undo pill, a bar that empties over 5 seconds.

```jsx
{pending ? <UndoNotice key={pending.number} onUndo={() => putBack(pending)} onExpire={() => startRun(pending)}>
  Started #{pending.number} with claude. It moved to In progress.
</UndoNotice> : null}
```

- **Hold the run until it ends** (owner 2026-10-04): move the card at once, start the agent in `onExpire`. Then undo costs nothing. Never start first and stop on undo.
- **It waits while you do**: hovering it or focusing into it pauses the clock. Reduced motion: no bar, a seconds count instead. Esc dismisses it, and the run goes ahead.
- **One at a time**: a second ▶ run ends the first (its run goes ahead). Key it by card number. **Any other notice waits for it** (owner 2026-10-07): a save-failed or refused notice shows only once the undo notice has ended; it never cancels or hides the held start.
- **Place it** bottom-centre over the board, 24px up; it sizes itself, up to 460px.

**`SaveFailedNotice`** (owner 2026-10-04): when a drop, an answer, a merge or an undo did not reach GitHub. Put the thing back first, then show it; it stays until try again or ✕. "Couldn't move #218 to Done." + a plain reason, never the raw error.

- **GitHub can't be reached** (owner 2026-10-04): `<GitHubUnreachable since="2 minutes ago" onRetry={…} />`, one band over the board, never per card. While it shows, refuse changes at the source (`CardDropVerdict(…, { offline: true })`, writing buttons disabled).

**Replaces in the app:** designed ahead of the app, no counterpart. Not checked against the app's current start-run code.

**Hosted by:** designed ahead of the app — the board, after `GrownCard`'s ▶ run. No host screen read.
