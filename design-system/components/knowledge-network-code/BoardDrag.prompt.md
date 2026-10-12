One-line: dragging cards on the board — the rule as a function, the card in hand, the slot it left, and the landing line.

```jsx
const no = CardPickRefusal(card)                            // before lifting: null, or the reason
const v = CardDropVerdict(card, fromRole, toRole)          // 'backlog' | 'progress' | 'review' | 'done'
<CardSlot height={measured} />                              // where it came from
<CardDropLine ok={v.ok} />                                  // in the gap it is over
<HeldCard refusal={v.ok ? undefined : v.reason}><IssueCard {...card} /></HeldCard>
```

- **A drag only changes the column** (owner 2026-10-04): a run never starts from a drag. Into In progress or In review is refused: "only a run moves cards here".
- **Some cards cannot be picked up at all** (owner 2026-10-07, adopted 2026-10-09): ask `CardPickRefusal(card)` before a drag starts. Refused while its run is going ("stop its run first"), or while its run waits on a person in a plan or review stage (`stage` in `CARD_HELD_STAGES`: "its run is waiting on you"). Refused, the card does not lift; cursor `not-allowed`, the reason as its `title`. This covers reorders too. A closed card's run is spent, so it may.
- **Reorder within a column** is otherwise always allowed, saved to the GitHub project's order. **Columns are compared by role** (owner 2026-10-07): a move between two backlog-role columns is allowed, run or not.
- **Done takes a card with no open run** and closes the issue; out of Done reopens it. A card with a run never leaves its role: "stop its run first" / "merge or discard its run first". **A closed card's run is spent** (owner 2026-10-07): pass the card's GitHub `state`, and a merged card leaves Done. The popup's reopen asks `CardDropVerdict(card, 'done', 'backlog')` too.
- **A start held for undo** (owner 2026-10-07): pass `{ starting: true }` while the card's `UndoNotice` shows; a drag out is refused with "its run is about to start".
- **A sorted column refuses reorders** (owner 2026-10-12): a sort is a view of the column, never written to GitHub. While the card's own column is sorted, pass `{ sortedReorder: true }` for gaps in that column; the pill says "sorted: clear the sort to move cards". A move to another column is asked as usual.
- **A valid drop is silent**; a refused one returns the card and says nothing on release. The system's drag verdict rules (`graph/DropVerdict`) apply: never colour the card in hand.
- **Keyboard:** Space picks up, arrows move, Space drops, Esc cancels; same verdict.
- **Moving between cards** (owner 2026-10-04): roving focus, one card in the tab order. Arrows, Home and End move focus via `CardFocusMove(columns, at, key)`; Enter grows. Arrows move the card only while it is picked up.

**Replaces in the app:** designed ahead of the app, no counterpart. Not checked against the app's board code.

**Hosted by:** designed ahead of the app — the board's columns. No host screen read.
