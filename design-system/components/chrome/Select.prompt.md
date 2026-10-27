One-line: the system's dropdown — the browser's own select with `TextInput`'s face and one drawn chevron.

```jsx
<Select size="md" value={value ?? ''} onChange={(v) => onChange(v || null)}
  options={[{ value: '', label: 'Leave the card alone' }, ...columns.map((c) => ({ value: c, label: `Move to “${c}”` }))]} />
<Select value={choice.model} onChange={onModel} ariaLabel="Agent model" options={models} />
```

- **Native underneath.** The list, keyboard and screen reader are the browser's; only the face is ours.
- **One arrow.** The browser's arrow is removed and replaced by one drawn chevron. Never add a `▾` as well.
- **Same face and height as `TextInput`** of the same size: raised surface, hairline, `--radius-md`, `--accent-primary` edge while focused.
- **`onChange` gets the value**, not the event.
- **Explain a choice.** `describedBy` links the select to the id of the hint that says what the choice means.
- **Show all options instead?** Use `RadioGroup` when the reader should see every option and why one is unavailable.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the `<select>` in
`SettingsPage.tsx`'s `MomentRow` and the model `<select>` in `BoardPage.tsx`'s `Role`. The
thesis demo's walk editor had a bare select, already replaced by `NodePicker`.

**Hosted by:** Knowledge Network Code's Settings page (one per moment row, `md`) and the Board
page's run panel inside a card footer (`sm`). Host screens read at `e544d81`.
