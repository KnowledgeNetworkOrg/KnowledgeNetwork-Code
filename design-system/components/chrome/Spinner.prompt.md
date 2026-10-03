One-line: a turning arc in the ink of wherever it sits, and the "Loading…" line built on it.

```jsx
<button>{isSaving ? <Spinner size={16} /> : <SaveIcon />} Save</button>
<LoadingLine />
<LoadingLine size="sm">Asking the agents which models they offer…</LoadingLine>
```

- **`currentColor`, never its own hue.** A busy button's spinner is the button's ink; a running step's is that step's colour.
- **No stylesheet.** The turn is SVG `<animateTransform>`, like `WalkerMark`.
- **Reduced motion is handled.** SVG animation ignores the setting, so the component reads it and draws the arc still.
- **Decorative by default.** Words beside it carry the meaning; `label` is only for a spinner standing alone.
- **`LoadingLine` says what is awaited** when the caller knows it.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — every `lucide-react`
`Loader2` with `animate-spin` (about twelve, across `BoardPage.tsx`, `RunsPage.tsx` and
`SettingsPage.tsx`), and the "Loading…" rows in `BoardPage.tsx` and `SettingsPage.tsx`
(`LoadingLine`), plus the run panel's "Asking the agents…" line (`LoadingLine size="sm"`). The
thesis demo has no counterpart.

**Hosted by:** Knowledge Network Code's three pages: inside buttons, under page headings, and in
a card's run panel. Host screens read at `e544d81`.
