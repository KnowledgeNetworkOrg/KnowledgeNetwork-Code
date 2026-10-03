One-line: one choice out of a few, every option visible — unavailable ones faint, with their reason.

```jsx
<RadioGroup legend="Agent" hint="writes and fixes" value={writing.agent} onChange={pickWriter}
  options={agents.map((a) => ({ value: a.name, label: a.name, disabled: !a.available, detail: a.available ? null : a.unavailableReason }))} />
```

- **Every option is shown.** One that cannot be chosen is faint, with a sunken mark, and its reason in `detail` beneath it.
- **Chosen = primary ring and dot** (`--accent-primary`, the system's "yes"). Keyboard focus adds `--ring-focus` to the mark, from the keyboard only.
- **Native radio underneath**, invisible: arrow keys and the screen reader are the browser's.
- **Legend and hint** draw the host's "Agent — writes and fixes" line.
- **A long list** is `Select`, not this.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the `<fieldset>` of
radios in `BoardPage.tsx`'s `Role` (agent and reviewer). The thesis demo has no counterpart.

**Hosted by:** Knowledge Network Code's Board page, the run panel inside a card's footer: two
groups stacked, each followed by a `Select` for the model. Host screen read at `e544d81`.
