One-line: the card's own text in the popup, split at its headings into sections that fold.

```jsx
<CardBody key={issue.number} markdown={issue.body} />
```

- **Sections that fold** (owner 2026-10-04, option C of `ideas/card-body-rig.html`): each heading is a row with a caret, the heading, its first line while closed, and its size ("4 steps", "3 files", "0 of 5 checked"). The first section starts open; "Open all" appears from two sections up.
- **Pass raw markdown**, as GitHub stores it. The headings are the folds; text before the first heading is always open.
- **No headings, no folds**: the card shows as one open block.
- **Parts inside a section** (owner 2026-10-06): the highest heading level used is the folds; a deeper heading folds inside the section above it, so "## What to build" reads "10 parts" and opens onto its "###" rows. Headings render `code`.
- **Lists draw their own markers** (owner 2026-10-06): "•", "1.", and an indented sub-point with "◦", one marker column in; sub-points are not counted in a section's size. `*italic*` draws as italic.
- **The rest of what GitHub renders** (owner 2026-10-06): `~~struck~~`, images (`![alt](url)`, full width at most), bare URLs as links, `#123` linked to the card's `repository` (pass it), `owner/name#123` and `@name` linked, "---" rules, GitHub's `[!NOTE]` alerts as a named quote, numbered lists that start where the markdown starts, `#####` headings, `\*` escapes. HTML comments are hidden; `<details>`, `<summary>` and `<br>` are read as text. Underscores are never emphasis, so `snake_case` outside backticks stays as written. Also: `<https://…>` links; `\|` inside a table cell is a pipe, not a column; an indented line with no marker carries the point above it on; an image that cannot load (a private repository's attachment) becomes a link with its alt text; a heading's links show as plain words, because the row is itself a button.
- **Code wraps** (owner 2026-10-06): a code block keeps its indentation and wraps a long line instead of scrolling sideways. A step's log and failure lines (`StepDetail`) wrap the same way and still scroll down past their height cap.
- **Tables** (owner 2026-10-06): a "|" table draws as a table, scrolling sideways when wide; its section reads "a table, 3 rows".
- **The opening "> " note** (owner 2026-10-06): the app's cards start with a quote addressed to the agent ("Written to be run by the tool…"). It draws as a quiet indented block with a hairline on its left, one paragraph per quoted paragraph, never as "> " characters run together. `[text](url)` links work everywhere, and `code` inside **bold** draws as code.
- **Not remembered**: each opening starts with the first section open. Key it by card number.
- **The text is exactly as written** (owner 2026-10-06, reversing 2026-10-04): every section, "Done when" included, stays where its author put it, whatever its name or format. Nothing moves to the side column. `omitDoneWhen` is ignored; `CardChecklist` and `CardDoneWhen` are deprecated.

**Replaces in the app:** in Knowledge Network Code (read at `e544d81`) — the issue text drawn as one plain block in the run page's card header. Not re-read for this change; confirm the exact file and symbol on adoption.

**Hosted by:** designed ahead of the app — the body of `CardPopup` when `Pipeline`'s card stop is selected. No host screen yet.
