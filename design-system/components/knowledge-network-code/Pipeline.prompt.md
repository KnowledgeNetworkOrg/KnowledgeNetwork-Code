One-line: a run as a row of clickable stops, the card first — the popup's spine; `mini` is the grown card's dots.

```jsx
<Pipeline steps={steps} selected={sel} onSelect={setSel} />
<Pipeline variant="mini" steps={steps} />
```

- **The card is the first stop** (≡), read at full width when selected. Owner's call, 2026-10-03.
- **Opens on the current step**; a card with no run opens on the card. The host owns `selected` and keeps it while the run moves.
- **Before a run, pass the steps ▶ start would run** (owner 2026-10-06), all `state: 'next'`, read fresh from the workflow and the current run settings each time the popup draws; never `steps={[]}`. Once a run starts, pass the run's own steps: it keeps the list it started with. A looping step is one stop until its rounds happen.
- **A stop is never wider than 200px** (`stopMax`, owner 2026-10-06): a short pipeline is centred at its natural size. Automatic.
- **A step that has not started cannot be clicked** (owner 2026-10-06): `'next'` stops are locked (`aria-disabled`, no hover, skipped by Tab); `onSelect` never fires for them. Build no "not started" detail.
- **Running and asking stops pulse** (SVG ring; still under reduced motion). A running stop stops pulsing when `active` is false — the run has gone quiet. Done ✓ moss, failed ✕ berry, asks ? acorn, not started hollow.
- **One continuous rail** through every mark, moss up to the last step that has started; each label centred under its mark and free to wrap (owner 2026-10-04: short links between boxed stops read as broken dashes).
- **Selected stop:** a held wash (`--surface-press`) and a bold name, no rule beneath (owner 2026-10-04). **Hover** washes other stops a step lighter; nothing moves.
- **Scrolls sideways when it does not fit** (owner 2026-10-04): stops shrink to 112px (`stopMin`), then the row scrolls with no scrollbar; a round arrow appears at an edge only while there is more that way. The selected stop is kept in view. Give it a definite width.
- **A step that runs again gets its own stop** (owner 2026-10-04), in the order they ran, named with its round ("review ×2", `round: 2`) and a unique `key`. Never one stop with a round picker: each round has its own events, time and cost. The rail scrolls when there are many.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the step list inside
`RunsPage.tsx`'s run card (one row per step with its status mark). The thesis demo has no
counterpart.

**Hosted by:** designed ahead of the app — `CardPopup` in the redesign
(`ideas/kn-code-redesign.html`, section 3), and `GrownCard` for `mini`. No host screen yet.
