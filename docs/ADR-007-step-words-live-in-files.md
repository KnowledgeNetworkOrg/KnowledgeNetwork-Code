# ADR-007 — A step's words live in a file, sealed by its commit

Decided 2026-09-20. Status: **accepted; the cards are named at the bottom.** Open parts are
listed there and are open on purpose.

This record **amends** `ADR-001-step-commits.md` §2 (*the commit message carries the human
summary*) and **extends** its §4: the next step still gets the tree and the diff, and now reads
the earlier steps' words from their files. It **agrees with** `ADR-002-remembering-runs.md` —
nothing new is stored outside the branch — and leaves `ADR-005-what-a-run-holds-and-when-it-lets-go.md`
untouched: the folder is part of the working copy a run already holds.

## The problem

A step's words — the plan, the review's findings, the fixing step's numbered reply — live in the
step's commit body. That was right when a commit was the only place to put them, and it has two
costs now:

- **The branch's log is the only readable copy, and it is made of prose.** `git log` on a run's
  branch is walls of text between the trailers; a person who wants the shape of the run reads
  through it, and the structured facts and the prose share one home.
- **The next step has to find the words in a message.** `IStepCommits.BodyAsync` reads a body;
  `#99` is written to hand the plan and an earlier review through it, and `#100` to quote the last
  review out of it. Each of those is a reader parsing a message that was written for a person.

The run already keeps a readable record on its own branch — `.kncode/runs/{id}.md` — but that is a
rendering of the run, not the steps' words, and nothing reads it back. What is missing is a place
for each turn's words: small, named, readable in the branch, and sealed by the same commit that
already seals everything else.

## The decision

**One file per turn, named by its step, written by the tool, sealed by the step's commit, and read
back from that commit.**

### 1. One file per turn

Every step that says something writes its words into `.kncode/runs/<runId>/`. The file holds
exactly what the step's commit body holds today, verbatim — the agent's closing words, or the
person's answer — so a prompt that quotes it quotes what was said. The tool writes it; the agent
never does (`ADR-001` §8). A step that says nothing — prepare, land — writes no file.

### 2. The name is the step's identity, its name, and its performer

**Amended 2026-10-12 by #374:** until then the number was the step's 1-based position in the run's
list, two digits (`<NN>`, so `02-plan-…`). A step inserted in front of a step that had a file moved
its position, and a reader would have looked under the wrong number, so the number is now the step's
identity.
Branches written before #374 still hold two-digit names.

```
<NNN>-<stepname>-<performer>.md
```

- **`NNN`** — the step's lasting identity (`ADR-004`, `#373`), zero-padded to three digits. The
  identity is given when the step is created and never reused, so a directory listing sorts near the
  order the run ran and the name never moves when a step is inserted in front of it (`#374`). The
  run record page (`#375`) gives the exact order. Gaps are normal. *(Marked 2026-10-13: #375 is
  still open, so no page gives the exact order yet.)*
- **`stepname`** — the step's own name, lowercased, with every run of characters outside
  `[a-z0-9]` folded to one `-`. Names are free text and two steps may share one (`ADR-004`); the
  number is what tells them apart.
- **`performer`** — `tool`, `person`, or, for an agent step, the two parts of what it ran with
  that tell two runs apart: the model and the effort, joined by `-` — `claude-sonnet-5-xhigh`.
  The program and its version stay in the commit's `Agent` trailer and on the record page; they
  are left out of the name to keep it short. A part that is not known is left out rather than
  guessed, and when there is no model the agent's own name stands in (`claude`, `opencode`). The
  same step run by a different model or effort therefore leaves a different name, which is the
  point of putting them there.

So a default run's folder reads:

```
002-plan-claude-sonnet-5-xhigh.md
003-edit-claude-sonnet-5-xhigh.md
004-check-claude-sonnet-5-xhigh.md
```

*(Superseded 2026-09-24 by ADR-008 §7: the default run also has a Review, so its folder reads
`002-plan-…`, `003-edit-…`, `004-review-…`, `005-check-…`. Marked 2026-10-13.)*

A run with one review round adds files for the review and the fix, under their own identities; an
approval step after the plan writes `003-approve-person.md`.

### 3. The commit is the seal, and the file is read from the commit

A later step reads an earlier step's words with `git show <commit>:<path>` — never off disk. The
step's commit id is already stored on the step (`ADR-003`), so the reader has everything it needs.
The copy on disk is a rendering, like the run record page: it exists so the branch is readable
while the run works, and a file an agent mangled on disk is not what the next step reads.

### 4. The commit message becomes one line and the trailers

The subject stays (`Plan — #42 …`, `Review — #42 …`) and the trailers stay; the body goes.
`git log` then reads as the shape of the run, and opening a commit shows the file it sealed. **This
amends `ADR-001` §2.** The one exception is landing's own cleanup commit, whose body explains the
removal; that is tool prose about the branch, not a step's words.

### 5. The next step is handed files, not an in-memory handover

What a prompt includes is assembled from named files out of named commits. `AgentStepRunner`'s
in-memory handover — the coordinator's `handover`, set from the previous step's result — is
retired, so the words have one home and a run that resumes behaves the same as one that never
stopped. A step that was handed "the previous agent step's words" is handed that step's file, read
from its commit.

### 6. A person's words take the same path

When an approval step is answered, the tool writes the person's answer into that step's file and
commits it, with `person` as the performer. The approval step itself is carded separately (`#145`,
`#146`); this record only says its words live where every other turn's words live.

### 7. The folder travels, and landing clears it away

The folder is committed with each step — deliberately not in `.gitignore`, exactly as the run
record already is — and excluded from the questions the tool asks git about what a run changed, by
the existing folder-wide filter. Landing's cleanup commit removes the folder and the page together
once the pull request carries the account, so the merged diff shows nothing of either. While a
draft is open mid-run, the files are visible in the branch, which is where a person co-reviews
(`#144`).

The run record page stays exactly where it is, `.kncode/runs/{id}.md`, beside the folder: it
remains a rendering of the run, never a source, and this record does not move it.

## What it costs, honestly

- **A name is computed, never scanned.** Both the writer and the reader build the name from the
  same step facts; the folder listing is never the source. If the two disagree the file is simply
  not found — a loud absence, not a silent wrong read.
- **Old runs have no files.** Absence is normal and means the words are in the commit body, as
  they were written. Nothing backfills them; the prompts treat missing material as empty, as they
  already do.
- **A long step name makes a long file name.** It is a name a person chose, and the number in
  front is what sorting and reading actually use.
- **The words are visible in an early draft.** While the run is under way, the pull request's file
  list shows the folder; landing's cleanup commit removes it before the merge. That is the same
  trade the run record already makes, with a longer window because the draft opens earlier.

## The cards

1. **`#143` — A step's words live in a file sealed by its commit** — §1–§5 and §7: the writer, the
   names, the reader, the retired handover, and landing's assumptions read from files.
2. **`#99`** — revised to read the plan and the earlier review from files.
3. **`#100`** — revised to read the last review from its file.

The early draft pull request (`#144`), the approval kind (`#145`), the window that answers it
(`#146`) and reading the person's pull-request comments (`#147`) are separate decisions; this
record says only that the words they carry live in files.

## Still open

- **Whether the run record page moves into the folder.** It stays beside it for now; moving it
  changes a path nothing needs changed.
- **Whether a resumed old run backfills its files.** Nothing reads an old run's words today; the
  rule is needed when resume (`#74`) is built. *(Marked 2026-10-13: #74 was built 2026-10-02 by
  #222, and is called Retry since #305; this question was not decided with it.)*
- **What a second attempt at the same step does to its file** (a retry, `#74`). One file per
  identity means the later attempt overwrites the earlier in the working copy while the branch
  keeps both commits. Not decided. *(Changed 2026-10-12 by #382, in place and without a mark;
  marked 2026-10-13: it said "One file per position". #74 was built 2026-10-02 by #222.)*
