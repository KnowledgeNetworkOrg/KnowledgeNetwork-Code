One-line: a run's steps as a row of segments, painted by state — the card face's picture of a run.

```jsx
<StepStrip steps={run.steps.map((s) => ({ name: s.kind, state: s.state }))} />
<StepStrip steps={['done', 'done', 'running', 'next', 'next', 'next']} />
```

- **One segment per step, every step**, including the ones not started.
- **Paint by state:** done moss, running pond, asks / fix acorn (caution), failed berry, not started a sunken track. `STEP_PAINT` holds them; a caller never picks a colour.
- **Spoken summary** when steps carry names.
- **The running segment sweeps** (a soft light band, every 2.2s) while the run is `active`; still once the run goes quiet and under reduced motion. Motion follows activity, not the state name (owner, 2026-10-04).

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the hand-drawn step bar
in `RunsPage.tsx`'s run card (one `<span>` per step, `bg-*` by `stateFill`). The thesis demo has
no counterpart.

**Hosted by:** designed ahead of the app — the redesigned board in `ideas/kn-code-redesign.html`
(one board, a run shown on its card). No host screen yet; the current `RunsPage.tsx` read for
context at `e544d81`.
