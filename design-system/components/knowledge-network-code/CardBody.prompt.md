One-line: the card's own text in the popup, split at its headings into sections that fold.

```jsx
<CardBody key={issue.number} markdown={issue.body} omitDoneWhen />
// in CardPopup's aside:
<CardChecklist items={CardDoneWhen(issue.body)} />
```

- **Sections that fold** (owner 2026-10-04, option C of `ideas/card-body-rig.html`): each heading is a row with a caret, the heading, its first line while closed, and its size ("4 steps", "3 files", "0 of 5 checked"). The first section starts open; "Open all" appears from two sections up.
- **Pass raw markdown**, as GitHub stores it. The headings are the folds; text before the first heading is always open.
- **No headings, no folds**: the card shows as one open block.
- **Not remembered**: each opening starts with the first section open. Key it by card number.
- **"Done when" lives in the side column** (owner 2026-10-04): `CardChecklist` there, `omitDoneWhen` here, so it shows once and from every stop. Read-only: ticking from the popup is not designed.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the issue text drawn as one plain block in the run page's card header. Not re-read for this change; confirm the exact file and symbol on adoption.

**Hosted by:** designed ahead of the app — the body of `CardPopup` when `Pipeline`'s card stop is selected. No host screen yet.
