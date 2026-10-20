One-line: the Done column — done cards grouped by close date, older weeks folded, the board's filter reaching GitHub's archive, and our own Done column for a board that has none.

```jsx
const roles = ColumnRoles(columns)                      // from the columns as GitHub gives them
const own = NeedsOwnDone(roles)                         // no done-role column: add ours at the end
const cols = own ? withClosedTakenOut(columns).concat([{ key: OWN_DONE_COLUMN.key, name: <OwnDoneName />, cards: closedCards }]) : columns
// the done-role column (or ours):
{ key, name, count: cards.length,                       // no sort, no onSort on this column
  children: <DoneColumn cards={cards} renderCard={(c) => <IssueCard key={c.itemId} … done={c.state !== 'OPEN'} />}
    open={open} onOpenChange={setOpen} dropLine={over ? <CardDropLine ok={v.ok} /> : null}
    archived={archived} archivedCount={board.archivedCount} archivedUrl={board.url + '/archive'} archivedState={archState} filterQuery={filter.query} onArchiveNeeded={readArchive} /> }
```

- **Done is a ROLE, never a name** (owner 2026-10-04): a project may rename its Done column or not have one. `ColumnRoles` picks the column; `done` on a card follows the issue being closed.
- **No Done-like column** (owner 2026-10-12, option A): add `OWN_DONE_COLUMN` at the end. It holds the board's closed issues, taken out of their GitHub columns so none shows twice. Its title is `OwnDoneName`: "Done" and a drawn ? in a ring whose tooltip says it is not a column on GitHub. Into it closes the issue (Status untouched); out of it to column X reopens and sets Status to X.
- **Groups by the date GitHub closed the issue** (owner 2026-10-12, option A): Not closed yet, This week (from Monday), Last week, then each month for a year, then Earlier. The first two are open; the rest show a name and a count and open on a click. "This week" at the top draws no head, so its first card lines up with the other columns' first cards. An open card in Done goes under "Not closed yet", so it is never hidden.
- **No search of its own; the board's filter reaches the archive** (owner 2026-10-20, option C, replacing 2026-10-12's "Search all N done cards"): pass the filter's words as `filterQuery`. Their first words fire `onArchiveNeeded` once; read the archive then. While the filter has words, the column ends in an "Archived" group of the matches (`ArchivedDoneCard`, linking to GitHub). The foot is one link, "N archived on GitHub ↗" (`archivedCount` + `archivedUrl`). `onSearchOpen` is deprecated: it now fires on the filter's first words, not on a press.
- **No sort on the Done column**: its order is the close date. The keyboard reads `DoneVisibleCards`, so arrows skip folded groups.

**Replaces in the app:** the done-role column's plain list of cards in `BoardPage.tsx`, where one exists; designed ahead of the app otherwise. Not checked against the app's board code.

**Hosted by:** `BoardFrame`'s done-role column, on the app's `BoardPage.tsx`. That page was not re-read for this component; the specimen draws it inside `BoardFrame` as the board card does.
