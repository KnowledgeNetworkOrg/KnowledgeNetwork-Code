# The implementation order — what to run next, and why

**Rewritten on 2026-10-08 from the owner's direction of 2026-10-07 and 2026-10-08; amended on
2026-10-11** for what merged since and for the append-only history (#373, #374, #375). The order is a
recommendation; the cards and the ADRs decide *what* each piece does, and this file says *when*.
Where this file and a card disagree about what a piece does, the card wins; where the tracker's
links and this file disagree, the links win. The GitHub milestones are the live list of each
milestone's cards; a backend card with no milestone is not scheduled. The design-system cards are
scheduled outside the milestones (see "Beside the milestones"). The `ready to run` label says a
card's text is signed off; it says nothing about order, and a card's own "Run after" line still
holds.

**The version this replaces** — its dated revisions from 2026-09-23 to 2026-10-07, its numbered
items, and the owner's decisions of 2026-09-23 and 2026-09-24 — is kept in
`docs/archive/IMPLEMENTATION_ORDER_2026-10-07.md`. A card or ADR that cites "item N", "decision N
of <date>" or a dated section ("Revised on …", "Where they meet") means that file. Those decisions
stand unless that file marks them replaced, reversed or deferred; most are now written into
ADR-008, ADR-009 and the cards that built them.

**Words used below.** A run's steps are grouped into five stages: Plan, PlanReview,
Implementation, Review and Delivery. **Land** is the last step, in Delivery: it merges the base
branch in, tests it and publishes. A **Check** runs the build and tests; a **Fix** is an
agent step that answers a failed Check or a review. A **pause** (a **Decide** step) stops a loop and
asks the person to continue, accept or stop. An **ADR** is one of the project's decision records
(`docs/ADR-*.md`), **`main`** is the branch every pull request merges into, and a run's **row** is
its record in the tool's own database on this computer.

**Parts of the code named below.** The **coordinator** walks a run's steps (`RunCoordinator.cs`).
The **step runner** runs one agent step and reads what the agent decided (`AgentStepRunner.cs`).
The **pull-request writer** writes the pull request's description (`PullRequestWords.cs`). On the
screen, the **opened card** is the popup that opens over the board when a card is opened
(`OpenedCard.tsx`), and the **run reader** is how the screens read runs from the backend
(`runs.ts`).

## The goal

**The tool runs on its own.** The owner presses Run and merges, and does not sit in the middle.
Today the owner does two jobs by hand that this order removes, one after the other:

1. **Watching for runs that went wrong quietly**: a run the tool stopped between two steps stays
   stuck, and answering a pause wipes the reason it paused. Milestone 1 fixes these.
2. **Reviewing every pull request** with two or more agents, for three to five rounds after it
   opens. Milestone 2 automates that.

## Why this order

- **Finish what is half done first.** The loop refactor (tracked in #318) is one card from done,
  and the review automation changes the loops it finishes.
- **Make one unwatched run safe before making many.** Automated review adds steps and pauses to
  every run, so the bugs that strand a run or lose a pause go first.
- **Automate review before the big rewrites.** Once the tool reviews its own pull requests, every
  later card is reviewed without the owner, the engine redesign's included.
- **Make the record true before showing it.** The history is made append-only (#373, #374) before
  anything draws it (#375), so what the board and the pull request show is never rewritten after.
- **Split the big test files before the cards that edit them are written.** Splitting the
  coordinator itself is the engine redesign, so it waits for it rather than being done twice.
- **Sharing across machines comes last.** It lets more people see runs; it does not make the tool
  run itself.

## Where things stand on 2026-10-11

- **Merged since 2026-10-08:** #94, the silence watch (PR #333); the two largest test files split
  (PR #339); #319, one set of pause facts (PR #340); #183, a Decide pause keeps its record (PR #346);
  #194, a stopped run is ended at the next start, with "find or open" for the pull request
  (PR #348); #269, where Land's conflict check adds its steps (PR #366). Design-system cards:
  KC-015 #293 (PR #338), KC-016 #297 (PR #332), KC-017 #302 (PR #347), KC-018 #303 (PR #337),
  KC-019 (PR #357), KC-020 (PR #360), KC-021 (PR #363), KC-022 #364.
- **Merging now, as they are:** PR #367 (#270, a resumed Land is tested again) and PR #365 (#280,
  a step's moves and costs shift with it). #365's shift is a stopgap that #373 removes.
- **Decided on 2026-10-11 (owner): a run's history is append-only.** Steps the tool inserts add
  their own history; nothing already written is renumbered or deleted; the final execution order
  is shown on the board and in the pull request. Split into #373, #374 and #375 below.
- **Runs at once:** up to five (`RunOptions.RunsAtOnce`). Cards that share no file outside the
  tests run side by side; cards that edit the coordinator or the step runner still run one at a
  time.

## Milestone 1 — "Review stage": finish what a run already does

**Ends with the recorded demo.** Everything the demo shows is built except what the cards below fix.
Steps 1 to 4 of the 2026-10-08 version (the silence watch, the test-file split, #319, #194 and
#183) have merged.

1. **Merge PR #367 (#270) and PR #365 (#280).** They share no file outside the docs and merge
   cleanly together (checked 2026-10-11).
2. **#373 — a run's history is append-only, and each step has a lasting identity it is filed
   under.** The store part: every step gets an identity when it is created, `StepMoves` and
   `StepCosts` name it, and no row is updated or deleted while its run exists. It removes the
   shift that #194 and #365 ship. Backend only; it edits the store and the coordinator, so it runs
   alone.
3. **#374 — a step's commits and files name it by its lasting identity.** Commit trailers gain
   `Step-Id`, and step files are named by it, so an insert never changes which commit or file
   belongs to which step. After #373.
4. **The recorded demo** — *not filed yet.* One real card, end to end, on the owner's repository:
   the agent and model chosen, the review loop ending on a clean review, a pause answered, the pull
   request merged. It closes the milestone.

The third part, showing the final execution order with each step's history (#375), is in
milestone 4 beside #314, whose record builder renders it.

**Taken out of the milestone on 2026-10-08:**

- **#172**, the trust warning becomes a note. Its fix has the tool write to the person's own
  Claude Code settings file (`~/.claude.json`) when they press a button in Settings, and ADR-010 §6
  says "No file is written into the person's own settings". It waits for the owner to choose
  between rewriting the card and an exception to §6. Its `ready to run` label, given on
  2026-10-05, was taken off on 2026-10-08 so that nobody starts it while it waits.
- **#251** and **#201** moved to milestone 2.

## Milestone 2 — "Review automation": reviews run the owner's way

**#328 is the design.** It automates the house review: two or more agents, at least one that did
not write the change; reviews as line comments on the pull request, each signed `<model>-<effort>`;
rounds until no agent has an open objection, with every answer checked against the new code, not
the reply; the owner merges. It also replaces the fixed round limits with measured progress and a
strictness level. It has six owner decisions, each with a proposed answer.

1. **#328's six decisions**, then #328 is split into cards written against `main` as it is then.
2. **#251 — a reviewer gives its verdict by pressing a button.** A draft awaiting the owner's read
   since 2026-10-03. Before the panel, because the tool reads every reviewer's verdict and a panel
   multiplies that reading; a misread verdict failed a whole run on 2026-10-01 (#217). ADR-010 makes
   a button the only way an agent decides. #319, which also edits how the step runner reads a
   verdict, merged on 2026-10-09; read #251 against it.
3. **First slice of #328** — *to be filed.* Two reviewers that differ by model or by role each
   round, their reviews posted on the pull request's lines and signed. Today's limits stay as the
   backstop.
4. **#213 — the findings ledger**, with **#309** (a finding first listed as Optional and later made
   Must fix counts as new). Each finding keeps an ID and a status across rounds, which gives the
   loop its progress measure: the number of open Must fix findings. #213 says "Not ready for an
   agent yet" and lists its own open questions (where the ledger lives, whether it replaces the
   loop's thread of earlier rounds or sits on top of it, whether the verdict follows from it, and an
   ADR-008 addendum); they are answered before it is written to run.
5. **Last slice of #328** — *to be filed.* The fixed round limits go, in the review, check and Land
   loops; strictness levels arrive; a cost ceiling pauses a run, never fails it. Only after step 4:
   without the progress measure nothing stops a loop whose every review finds something new.

**#201 — the effort is chosen where the model is.** Fits anywhere in this milestone: a reviewer is
named by its model and effort, and the panel's cost grows with the effort. It edits
the coordinator, so no other card that edits the coordinator runs beside it.

**#356 — a Fix does what the person asked at a review pause, Optional findings included.** Small,
prompts and ADR-008 only, so it runs beside any backend card; a draft awaiting the owner's read.

Related and not scheduled: #188 (a reviewer may run a probe to prove a finding), #81 (a reviewer
that catches cross-cutting problems), #187 (the reviewer is told which branches clash), #147
(other people's pull-request comments, parked).

## Milestone 3 — "Engine redesign"

**The whole backend coordinator is redesigned** (owner, 2026-10-07). It is not designed yet: a
design session comes first, and its cards are filed when the design is. This is where
the coordinator is split. The roadmap in #268's design record comment, and the placeholder
cards closed on 2026-10-07 (#320 to #326), are input to that design, not its plan.

- **#287 — the repo separates into two solutions,** code analysis and the code runner. Its shape
  waits for the owner's agreement. The analysis half could move at any time; the runner half is
  this redesign.
- **Starts after milestone 2**, so its pull requests are reviewed by the panel.

## Milestone 4 — "Shared across machines"

**A finished run is read from its pull request on any computer** (ADR-011). The order, from
ADR-011's cards:

1. **#313** — each agent step's commit says what it spent. Before #90: a run whose row goes before
   it loses its cost. (#302, KC-017, the pull request carries the run, merged on 2026-10-10.)
2. **#90** — a merged pull request, or a closed one on a finished run, lets its run go, row
   included. Then **#91** — a failed
   or cancelled run lets go of its working copy after a set number of days.
3. **#314** — one record builder for the run block, the run record page and its cost table. After
   #313; before or after #90. Its trimming rules wait for the owner. It keys spending by step:
   after #374 that key is `Step-Id`.
4. **#375 — the board and the pull request show the run's final execution order, each step with
   its own history.** With #314 or right after it, and after #373 and #374. Its three questions
   (dropped steps, how much history in the pull request, where the board shows it) wait for the
   owner.

#313, #90, #91, #314 and #375 are drafts awaiting the owner's review.

**Not designed: seeing a run still in progress from another computer.** The owner and the designer
asked for it on 2026-10-05; no card records it yet, so this paragraph is its written record. The
vision document's section "One computer, one person, one running copy of the tool" (`docs/VISION.md`)
allows other computers to read finished runs only, so this needs its own decision before any card.

## Beside the milestones

- **The design-system cards** (KC-0NN, from the claude.ai design system) are scheduled here, outside
  the milestones, and run beside the backend cards. The one exception is #302 (KC-017), which is in
  milestone 4 because it had to run before #90; it merged on 2026-10-10. Next: #355 (KC-023,
  merge a finished run's pull request from the grown card), now that KC-022 has merged, then #362
  (KC-024, at most three avatars). #329 (the board shows a run queue held because an allowance ran out, and lets
  a person release it) is not ready: where the board shows it is a design decision first, since
  KC-013 removed the only screen that showed it. Check each card's files against what is running;
  the board page (`BoardPage.tsx`), the opened card and the run reader are shared often.
- **"Plan stage"** (#95, #151) is not placed in this order. The decisions of 2026-09-23 about it
  stand.

## How cards run side by side

- Cards that edit the coordinator or the step runner run one at a time. Cards that change only the
  screens, or only the instructions given to agents (the prompts), run beside them.
- Every card is read against `main` before it runs. Text a card dictates that was written before a
  later merge can undo that merge: #173's card would have reverted #219's Check rule, and review
  caught it before PR #258 merged. Compare dictated text with `main`.
- A pull request opened by a run is reviewed by the house rule until milestone 2 automates it.

## What waits on the owner

- Merge PR #367 and PR #365.
- Reading #373 and #374 before they run.
- #328's six decisions, then reading #251 and #356; #213's open questions, and reading #309.
- Reading the drafts of milestone 4: #313, #90, #91, #314 and #375, with #375's three questions.
- PR #344, ADR-012 (the tool is connectors and setup, run by each person on their own machine).
- #172: rewrite the card or make an exception to ADR-010 §6; its `ready to run` label goes back on
  after.
- #287's shape, and the trimming rules in #314.
- #329: where the board shows a held run queue (a design decision).
- Whether to file the recorded demo as a card.
