One-line: the board's frame — title row with Refresh, the filter row on its own line, then columns that each scroll on their own.

```jsx
<BoardFrame
  title={board.title}
  meta={summarise(board)}
  tools={<RefreshButton busy={isRefreshing} onClick={() => load()} />}
  filters={<FilterRow value={filter} onChange={setFilter} options={FilterOptions(allCards)} />}
  notice={noMatch ? <NoMatchNote query={FilterWords(filter)} onClear={() => setFilter(EMPTY_FILTER)} /> : null}
  columns={board.columns.map((c, i) => ({ key: c.name, name: c.name, count: c.cards.length, matches: on ? hits(c) : undefined,
    children: c.cards.length ? c.cards.map(card => <IssueCard … filter={CardFilterProp(cardOf(card), filter)} />) : <EmptyColumn role={roles[i]} /> }))}
/>
```

- **Each column scrolls on its own** (owner 2026-10-05, option B), under its own title. A short column stays short and keeps its cards in view; a long one fills the board's height.
- **A long column runs to the bottom edge** (owner 2026-10-09): no air under the columns (`BOARD_METRICS.bottom` 0), and a column that fills the height squares its bottom corners, so its cut-off cards show there is more to scroll. Put nothing under the frame.
- **The shell must be a full-height column** with the header `flex: none` and the board `flex: 1; min-height: 0`. A page that scrolls lets a long column grow the page instead.
- **The title row never scrolls.** Each column's title floats over the column's top as frosted glass (`COLUMN_GLASS`, owner 2026-10-12): a card scrolling up passes visibly under it, never sliced on a line. No shadow, no rule.
- **A column's scrollbar is drawn by the frame** (owner 2026-10-14, `COLUMN_BAR`), so it looks the same in Firefox and Chrome. Always shown: 4px while the pointer is elsewhere; 7px, a wash and both arrows while the pointer is anywhere in the column. The well hides the browser's bar (`data-sb-none`, needs the current `tokens/base.css`) and still scrolls natively. Built in: never style a column's bar or give it one back.
- **The filters have a line of their own**, left-aligned, under the title row (owner 2026-10-05). **Refresh sits alone** at the title row's right end: beside the filters it read as one.
- **`RefreshButton`** is the original app's button in the system's paint: raised, bordered, the mark and "Refresh"; the mark becomes the spinner while `busy`.
- **Narrow windows** scroll the row of columns sideways. The columns still reach the bottom edge, and the frame's own sideways bar floats over their foot (owner 2026-10-12): a browser's bar cannot overlap the cards, so the row hides it (`data-sb-none`) and keeps scrolling natively. Built in: never give the row a scrollbar back, or pad for one.
- **A click on the background, or Esc, clears the selection**: pass `onBackgroundClick` and shrink the grown card in it. Cards, buttons, fields and menus never count as background; your own Esc handlers call `preventDefault` so they are not also a deselect.
- **Drag the air to scroll** (owner 2026-10-06): a drag that starts where there is no card or control scrolls that column up and down, and selects nothing. When the board scrolls sideways, a drag that starts mostly sideways scrolls the board, and a press in a gap between columns drags the board sideways (owner 2026-10-12, reversing "only up and down"). A drag picks one direction at the start and keeps it, so an up-and-down drag never drifts the board. A drag inside a card still selects its text. Built in: pass nothing, add no drag-to-scroll of your own. Under `DRAG_SCROLL_SLOP` (4px) it is still a click.
- **A card that changes column by itself glides there** (a run, a refresh); the one the person dropped does not: pass it as `placedByHand`. The frame finds cards by your `data-face` / `data-open` wrappers.
- **A picked card comes into view** with `CardIntoView(cardEl)`: its column scrolls, then the board sideways, only as far as needed. Call it after the render that grows the card.
- **Cards sit centred in their column** (owner 2026-10-12): 16px either side, the drawn bar's 12px strip inside the right 16, so every card is 238px wide in every browser, scrolling or not. The column title lines up with them: its name on the cards' left edge, its count on their right. Built in.
- **Every column is one width**, Done included (owner 2026-10-05): boards differ in how many columns they have, so a board that does not fit scrolls sideways.
- **Each column can be sorted** (owner 2026-10-12): pass `sort` and `onSort` and its title draws the sort button (the bell list's mark) before the count. The menu offers created and last updated (owner 2026-10-12: created replaced issue number, which counts per repository and has nothing for a draft). The open menu lies over the column's cards, edge to edge with them, lifted. Recently updated and created need each card's GitHub `createdAt` and `updatedAt` in the board read. **A sort is a temporary view**, remembered on this computer and never written to GitHub; **no "your order" row** (owner 2026-10-12): while a column is sorted, the menu's last row, "clear sort" (with `SortClearMark`, its words lined up with the sort names), clears it and GitHub's order comes back (`onSort('own')`). **Either way round** (owner 2026-10-12): picking the sort that is already on flips it, newest first ↔ oldest first; the mark's arrow points down or up, and the ticked row says what picking it again does. `onSort` receives the new value with its direction (`'number:asc'`); store it as given. **A sort is a view**: draw the cards through `SortColumnCards(cards, sort)`, never write the sorted order to GitHub, and pass `{ sortedReorder: true }` to `CardDropVerdict` for a reorder inside a sorted column, which is refused ("sorted: clear the sort to move cards"). A move to another column still works. **Remembered per column** on this computer: `ColumnSortStore.read(boardId)` / `.write(boardId, map)`.
- **Columns are drawn only through `columns`**, so a title can never sit over the wrong well.
- **Column width is 270** (derived: a 250px card, the width the title's three-line cut was judged at).

**Replaces in the app:** `src/frontend/src/pages/BoardPage.tsx` — the page's own `<header>` (title, summary, and the Refresh button with lucide's `RefreshCw`, which `RefreshButton` replaces), the `flex gap-4 overflow-x-auto` row of columns, and the local `Column` component's `<section>` and `<header>`. The page's `p-6` padding goes too. `src/frontend/src/App.tsx`: the shell's `min-h-screen` becomes a full-height column.

**Hosted by:** `src/frontend/src/pages/BoardPage.tsx` at `f40b583`, read 2026-10-05. The board owns its layout; nothing overlaps it except the card popup and the floating undo notice, both above it.
