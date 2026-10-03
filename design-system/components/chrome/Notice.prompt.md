One-line: a notice inside a page — info, caution or danger — in a washed box with its own mark.

```jsx
<Notice tone="danger" title="Could not read the board"><span style={{ fontFamily: 'var(--font-mono)' }}>{error}</span></Notice>
<Notice><b>Saving this page changes nothing on GitHub.</b> A run moves its card only to the column you choose.</Notice>
<Notice tone="caution" size="sm">One setting points at a column this board does not have. Pick again, or leave it.</Notice>
```

- **Tone by meaning.** info = a fact to know; caution = needs you or will go wrong if left; danger = already went wrong. Pond, acorn and berry respectively. In Knowledge Network Code acorn means caution (owner, 2026-10-03, option C on `ideas/acorn-progress-rig.html`).
- **Three mark shapes** — circle, triangle, octagon — so the tones differ without colour.
- **The body wraps anywhere.** Error text and paths have unbroken words; the component handles it so no caller has to (KC-006 was this fault).
- **Not a dialog.** A notice sits in the flow and blocks nothing; a modal question is `WarningDialog`.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the hand-drawn error
boxes in `BoardPage.tsx` (header error), `RunsPage.tsx` (header error) and `SettingsPage.tsx`
(page error and `BoardStatus`'s error), `SettingsPage.tsx`'s `Note` (info) and its
missing-columns box (caution). The thesis demo has no counterpart.

**Hosted by:** Knowledge Network Code's Board, Runs and Settings pages, under the page heading
or inside a settings section. Host screens read at `e544d81`.
