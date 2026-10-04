One-line: the board's waiting and empty states — the first read, a card saving, and an empty column's line.

```jsx
{loading ? <><BoardLoading />{columns.map((c) => <Column key={c.id} head={c.name}><CardPlaceholder /><CardPlaceholder lines={1} /></Column>)}</> : null}
{cards.length ? cards.map(…) : <EmptyColumn role="review">{dragOver ? <CardDropLine ok /> : null}</EmptyColumn>}
<IssueCard … saving />   // its footer shows <SavingLine /> until GitHub confirms
```

- **First read** (owner 2026-10-04): one `LoadingLine` above the board ("Reading the board from GitHub…") and still card-shaped placeholders in each column. Swap them for cards in one go.
- **A card after a drop** is already where it landed, at full strength, with "saving…" in its footer until GitHub confirms. On failure it goes back and `SaveFailedNotice` speaks. Never faded.
- **An empty column** says what it is for: "Nothing running.", "Nothing to judge.", "Nothing done yet.", "Nothing in the backlog." At least one card tall, so a drag can land in it.

**Replaces in the app:** designed ahead of the app, no counterpart. Not checked against the app's board code.

**Hosted by:** designed ahead of the app — the board's columns. No host screen read.
