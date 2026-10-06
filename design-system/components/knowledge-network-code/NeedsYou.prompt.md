One-line: the bell in the app header and its "Needs you" list — runs that ask you, are ready to judge, or failed.

```jsx
const items = board.cards.map((card) => { const run = shownRun(runsFor(card, runs)); return NeedsYouEntry(card, run, lastEventAt(run)) })
<nav …>
  … <CountBadge value={running} label="running" />
  <span style={{ display: 'flex', alignItems: 'center', gap: 2 }}>
    <NeedsYou items={items} onPick={(it) => openCard(it.key)} />
    <NavLink to="/settings">⚙</NavLink>{/* 34px, centred, like the bell */}
  </span>
</nav>
```

- **Only what needs you** (owner 2026-10-05): a run that asks you something, one ready for your verdict, one that failed. "Can start now" joins when the app reads blockers.
- **The sentence is the component's**: `NeedsYouEntry` words it from the run. Never word it in the host.
- **Three tiers per entry** (owner 2026-10-05): the card's dot and the kind as its run chip, centred on one line, with the wait at the right, the title as the headline, then one quieter sentence, every kind alike.
- **Newest first, flippable**: the sort button (a drawn mark, no words) turns it to oldest first and back; the count in acorn on the bell only when something is there. Empty, the list says "Nothing needs you." and what would appear.
- **Closes itself** on Esc, a click elsewhere, or a pick; focus goes back to the bell on Esc.
- **The keyboard is its own**: opening moves focus to the first entry; ↑ ↓ Home End move, Enter picks.
- **Bell and ⚙ are a pair** (owner 2026-10-05): the bell sits directly before the settings button, 2px apart, both 34px boxes centred on the header's line, the same `--text-2` ink. The gear stays the app's lucide `Settings`, at 18 (the bell's size) instead of today's 17. The running count keeps the header's wider gap before them.
- **A pick opens the card**: the popup on its current step once KC-010 lands; until then grow it on the board.
- **"needs me" in the filter row** reads the same states (`NEEDS_YOU_STATES`).

**Replaces in the app:** `src/frontend/src/components/Navigation.tsx` — nothing today; it is new. With KC-013 the Runs tab and its live badge go; the header's running count becomes `CountBadge` beside the bell.

**Hosted by:** `src/frontend/src/components/Navigation.tsx` at `f40b583`, read 2026-10-05: a paper bar, brand at the left, ⚙ at the right (`ml-auto`), no overflow clipping.
