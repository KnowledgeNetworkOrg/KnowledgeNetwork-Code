One-line: the board's filter row — search, "has a run", "needs me", and label, assignee and priority menus.

```jsx
const [filter, setFilter] = useState(EMPTY_FILTER)
const fc = (card, run) => ({ title: card.title, labels: card.labels, assignees: card.assignees, priority: card.priority, runState: CardRunState(run) })
<FilterRow value={filter} onChange={setFilter} options={FilterOptions(allCards.map(c => fc(c, shownRun(c))))} />
<IssueCard … filter={CardFilterProp(fc(card, run), filter)} />
```

- **A miss fades, a hit stays** (owner 2026-10-04, option B; kept 2026-10-05): the cards stay in place, so the board keeps its shape. The title's matching words take the filter highlighter.
- **The search looks in titles and labels.** Menus: any picked value in one menu; every part across menus.
- **"needs me"** matches the bell's three states (`NEEDS_YOU_STATES`).
- **Nothing in the row changes width** (owner 2026-10-05: it moved on a click). A menu's word stays "label ▾"; a pick shows as its on state and the tooltip names what is picked. Menus offer only what the board has; an empty menu is not drawn.
- **Its own line**, left-aligned under the title, so "clear" appearing at the end moves nothing.
- **"clear"** shows while anything is on. Nothing matching: `NoMatchNote` with `FilterWords(filter)`.
- **Assignee stays** (owner 2026-10-05). The face draws no assignees; the grown card and the popup do (`CardAssignees`), so a match can be checked by opening the card.

**Replaces in the app:** designed ahead of the app, no counterpart — `BoardPage.tsx` has no filter today.

**Hosted by:** `src/frontend/src/pages/BoardPage.tsx` at `f40b583`, read 2026-10-05, via `BoardFrame`'s `filters` line. Its menus open downward, left-aligned, over the columns; the line sits above the columns, so nothing clips them.
