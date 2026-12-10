# The implementation order — what each milestone is for, and why in this order

**Rewritten on 2026-10-12 around goals** (owner, 2026-10-12): the plan says what each milestone
is for, how to tell it is reached, and which rules decide the order inside it. It no longer
tracks progress or lists cards line by line, because those details went stale within days of each
rewrite.

**Amended on 2026-10-13 for ADR-013** (#410): the words used below, milestone 2 and milestone 3's
reviewers follow its rules.

**Amended on 2026-10-15 for ADR-015** (#455): the "Test foundations" milestone, beside the others.

**Amended on 2026-10-16 for the engine refactor** (owner, 2026-10-16): the engine redesign is
delayed, and will be done in stages rather than in one step. First an engine refactor, which
changes no behaviour, comes after Test foundations and before the review cards that edit the run
engine (#484).

**Amended on 2026-10-22 for ADR-012's addendum of that date** (owner, 2026-10-22): milestone 4
is rewritten around several projects on one computer and runs seen from other computers while
under way. The settings cards are its first stage, and it comes before milestone 3.

**Amended on 2026-12-09 for epic #438** (#859): cost is reporting only, and no ceiling is planned.

## How this file stays true

- **Nothing here changes because a card merged.** A line that would need editing when work
  happens belongs on the card, the milestone or the board instead.
- **The live state is on GitHub:**
  - each milestone's cards are its GitHub milestone, and a backend card with no milestone is not
    scheduled;
  - what is ready and what is running are the board's columns;
  - the `ready to run` label says a card's text is signed off. It says nothing about order, and the
    card's own "Run after" line still holds;
  - what waits on the owner carries the `needs decision` label, or says on its first line that it is
    a draft awaiting the owner.
- **The cards and the ADRs decide *what* each piece does; this file says *why* it comes when it
  does.** Where a card and this file disagree about what a piece does, the card wins. Where a card
  and an ADR disagree, the ADR wins (`CLAUDE.md`, Rules).
- **Edit this file when a goal, a milestone or an ordering rule changes**, not otherwise.

**Earlier versions.** `docs/archive/IMPLEMENTATION_ORDER_2026-10-11.md` is the card-by-card
version of 2026-10-08, amended 2026-10-11; a card or ADR that cites a line or a numbered step of
`IMPLEMENTATION_ORDER.md` written from 2026-10-08 until this rewrite merged means that file. The version
before it, with the owner's decisions of 2026-09-23 and 2026-09-24, is
`docs/archive/IMPLEMENTATION_ORDER_2026-10-07.md`; a citation of an "item N", a "decision N of
<date>" or one of its dated sections means that file, and those decisions stand unless it marks
them replaced, reversed or deferred. *(Changed 2026-10-13 by the owner: the archive decides
nothing. Those decisions, and where each stands now, are in the addendum of 2026-10-13 at the end
of this file; a citation of one still means the archived wording.)*

**Words used below.** A **run** takes one card through its steps in an isolated copy of the
repository and opens a pull request. A **review** is an agent judging the change, and sorting what
it finds into **Must fix** findings, which send the change back for a fix, **Optional** ones, worth
fixing, and **Nits**, minor ones; the strictness level says which get fixed. A **loop** is the
tool repeating a fix until something passes: the review loop, which also fixes what the build and
tests (the **Check**) find, and the loop at **Land**, the last step, which resolves merge conflicts and answers a failing Check
there. A **pause** stops a run between two steps and asks a person to choose: continue with
feedback, continue without resolution, or pause the run. The **second reviewer** joins the review
to sign it off, preselected on a different model; a **strictness level** is one of five
named rows for how hard the review loop is; a **cost ceiling** is a spending limit for one run.
*(Withdrawn 2026-12-09 by the owner, #859: no ceiling is planned; cost is reported, never acted on.)*
The **run engine** is the backend part that takes a card through its steps
(`src/backend/KnowledgeNetworkCode.Orchestration/Runs/`), and the **coordinator** is its central class,
which starts runs, takes a person's actions and walks a run's steps until the engine refactor
splits it. *(Changed 2026-10-16: the coordinator was "the backend part that walks a run's steps".)*
An **ADR** is one of the project's decision records (`docs/ADR-*.md`).

## The goal

**The tool runs on its own.** The owner presses Run and merges, and does not sit in the middle.
Today the owner does two jobs by hand, and the first two milestones remove them one after the
other:

1. **Watching for runs that go wrong quietly** — milestone 1.
2. **Reviewing every pull request** with two or more agents, over several rounds — milestone 2.

## Why this order

- **Make one unwatched run safe before making many.** Automated review adds steps and pauses to
  every run, so whatever strands a run or loses a pause goes first.
- **Split the engine before building review into it.** Most of milestone 2's cards edit the
  coordinator, one class doing a dozen jobs, and cards that edit it run one at a time. Split
  into parts by job first, each card edits the part it is about, cards on different parts run side
  by side, and nothing is built into the coordinator only to be moved out again. *(Changed
  2026-10-16 by the owner. This replaced "Automate review before the big rewrites", which put
  milestone 2 before a redesign so the tool could review the redesign's pull requests. The
  redesign is delayed until after milestone 2, so that still holds for it; the refactor's pull
  requests are reviewed by the house rule.)*
- **Refactor right after the tests are rewritten.** A refactor changes no behaviour, so the tests
  are what show it worked, and until Test foundations' last stage merges the coordinator's and the
  step runner's tests are still being rewritten. *(Added 2026-10-16 by the owner.)*
- **Make the record true before showing it.** A run's history is never rewritten after it is
  written, so what the board and the pull request show of it stays true.
- **Tidy code before the cards that edit it are written.** *(Changed 2026-10-16: this said "but not
  code a redesign is about to replace", and left splitting the coordinator to the redesign. The
  engine refactor now does that split.)*
- **Sharing across machines comes last.** It lets more people see runs; it does not make the tool
  run itself.
  *(Changed 2026-10-22 by the owner: it comes before milestone 3. The reasons, the writer's, which
  the owner accepted when choosing it: no stage of the redesign is designed yet, most of milestone 4
  changes settings, the board and the pull request rather than the run engine, and milestone 2's
  roles call for a model per role set once.)*

## Milestone 1 — "Review stage": one run goes from Run to merge without being watched

**For:** a run that is not watched either finishes or stops where a person can see why. A run the
tool stopped between two steps does not stay stuck, a pause keeps the reason it paused, and a
run's history stays true when the tool adds steps to it.

**Reached when:** the recorded demo. One real card, run end to end on the owner's repository: the
agent and model chosen for the run, the review loop running until a review comes back clean, a
pause answered if the run stops at one, and the pull request merged from the board. The card
chosen for the demo is in the milestone and says so in a comment.

## Before milestone 2 — "Engine refactor": the run engine is split into parts, and nothing behaves differently

*(Added 2026-10-16 by the owner. It takes from milestone 3's redesign the split into manageable
parts; the redesign itself is delayed.)*

**For:** the run engine, the part of the backend that takes a card through its steps, is split
into parts by the job each does, and the parts that belong together sit in one folder. The
coordinator is left as the front door that takes a person's actions and hands the work on. No
card changes what the tool does.

**Reached when:** the epic's "Done when" holds (#484); the epic holds its stages and their order.

**The order inside it:**

- **It starts when Test foundations' last stage has merged**, for the reason under "Why this
  order".
- **Sort the files into areas first, then untangle the types they share, each alone.** Sorting
  moves every file in the engine and its tests, and anything running beside it collides on every
  file.
- **Then the self-contained pieces**, out of the step runner and out of the coordinator, side by
  side because they edit different classes.
- **The coordinator's core last.** Its live attempts, its one-writer-per-run rule and its queue
  share live state, so its shape is agreed with the owner before its cards are written.
- **A move changes no behaviour.** A bug found while moving code is filed as its own card, not
  fixed inside the move.
- **Every other card that touches the run engine waits.** A card, in any milestone or none, that
  adds or edits a file in the run engine or its tests waits from the refactor's first stage until
  its last has merged, and is read against the new layout before it runs. A card that touches
  neither runs at any time.

## Milestone 2 — "Review automation": reviews run the owner's way

**For:** the tool does the house review that the owner does by hand today. Two agents, at least
one that did not write the change (one, at the lowest level, Minimal), review on the pull request's lines, each signed
`<model>-<effort>`. Rounds go on until no agent has an open objection, with every answer checked
against the new code, not the reply. Fixed round limits give way to measured progress and a
strictness level, review and test become one sealed block that tests first, and a cost ceiling
pauses a run, never fails it. *(The cost ceiling is parked, 2026-10-13: cost is an epic of its own,
ADR-013's addendum of that date on the cost ceiling. The fixed round limits do not give way: they
are the person's settings, its addendum on loop limits.)* *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: they
have a team default in the profile, which the person's own setting overrides.)* *(Withdrawn
2026-12-09 by the owner, #859: no cost ceiling is built or planned, and no run pauses for cost.)*
The rules are
`ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md` (owner, 2026-10-12 and 2026-10-13,
#328's six decisions, revised with the owner's answers to its audit). A conflict judge watches each
run and records what goes wrong (`ADR-014-a-conflict-judge-watches-each-run.md`). The owner still
merges.

**Reached when:** a run's pull request arrives reviewed to agreement as far as the tool can take
it, and its description names anything that reached it unreviewed, so the owner's job on it is to
read those parts and merge. Agreement is the aim, not a promise (owner, 2026-10-12): what the
merge-conflict loop at Land changes, a pause continued without resolution, and a file a reading step
changed reach the pull request after the last review, and are named there. Only under the Exhaustive level is the first reviewed,
once (ADR-013 §10).

**The order inside it:**

- **It waits for the engine refactor.** Its cards that add or edit a file in the run engine or its
  tests run once the refactor's last stage has merged, as every such card does (above). A card
  that touches neither runs at any time. *(Added 2026-10-16 by the owner.)*
- **The design is decided.** ADR-013 holds the rules, and #328 is the parent of the cards it split
  into. Each card is read against `main` before it runs.
- **A verdict comes from a button before a second reviewer doubles the verdicts.** The tool reads
  every reviewer's verdict, and a misread verdict has already failed a whole run (#217). ADR-010
  makes a button the only way an agent decides.
- **Findings get IDs before anything counts them.** The progress count, the second reviewer's
  list of findings with their answers, and the line a posted comment sits on all read the findings
  ledger (#213). *(Changed 2026-10-14: the posted comment is one table of the ledger's findings,
  each linked to its line; ADR-013's addendum of that date on posting reviews.)*
- **The conflict judge records before the rules it tests are built.** Its first card, after the button
  server (#251) and the always-kept cost total (#411), collects what goes wrong in today's runs, so
  the counts exist before the fixed limits go (ADR-014). *(Changed 2026-11-01, #552: it did not
  wait for #411, which is parked with all cost work in #438.)* *(Changed 2026-12-09 by the owner,
  #859: #411 is a reporting card, no longer parked, and neither waits for the other.)*
- **Progress is measured, and the cost ceiling built, before the round limits go.** Without a count
  of open findings that holds across rounds, nothing stops a loop whose every review finds something
  new; without a ceiling, nothing stops one that creeps (ADR-013 §6). *(Changed 2026-10-13: the
  round limits do not go. They are the person's settings, and a measure or a ceiling only adds to
  them; ADR-013's addendum of that date on loop limits.)* *(Changed 2026-11-01, #552: the
  progress measure is not built; only the person's limit stops the review loop, ADR-013's addendum
  of 2026-10-28, #418.)* *(Changed 2026-12-09 by the owner, #859: no cost ceiling is built, and the
  note of 2026-11-01 stands.)*
- **Two reviewers one after the other before two side by side.** Running them together changes how
  a run walks its steps, so it comes once the second reviewer works, and runs alone.
- **A run's cost is kept before a ceiling is checked against it.** Today cost is stored only where
  a diagnostics switch is on, so a running total that does not depend on it comes first, and the
  ceiling's default amount is set from real runs after it (ADR-013 §7). *(The ceiling is parked,
  2026-10-13. Whether the always-kept total (#411), which the conflict judge's first card waits
  on, stays here or goes with the cost epic is still the owner's to say.)* *(Changed 2026-11-01,
  #552: it went with the cost epic, #438, and carries the `parked` label.)* *(Changed 2026-12-09 by
  the owner, #859: #411 is the reporting card of #438 and carries no `parked` label, and no ceiling
  is checked against any cost.)*
- **Smaller cards that only change what agents are told, or only what the pull request says,** run
  beside the rest.

## Milestone 3 — "Engine redesign": delayed, and done in stages

*(Delayed 2026-10-16 by the owner: as one piece of work it was too ambitious.)*

**For:** the whole backend coordinator is redesigned as generic parts, which can be drawn as a
graph in the long term (owner, 2026-10-04 and 2026-10-07).

**Reached when:** not designed yet. It is not one rewrite but a series of stages, each leaving a
working engine, and each designed when its turn comes. The roadmap in #268's design record
comment, and the placeholder cards closed on 2026-10-07 (#320 to #326), are input to that design,
not its plan.

**The order inside it:**

- **It starts after milestone 2, from the refactored engine.** After milestone 2, so its pull
  requests are reviewed by the tool's own two reviewers. From the refactored engine, so each stage
  reworks one part at a time instead of one large class. *(Changed 2026-10-16: the second reason
  is new.)*
  *(Changed 2026-10-22: it starts after milestone 4, which now comes before it.)*
- **One stage at a time.** A stage is designed, built and merged before the next is designed, so
  what the earlier stage taught shapes the next.
- **Splitting the repository into two solutions (#287)** waits on the owner and is not placed.
  *(Changed 2026-10-16: its runner half belonged to this milestone.)*

## Milestone 4 — "Shared across machines": several projects on one computer, and every computer sees each run

*(Rewritten 2026-10-22 by the owner, for ADR-012's addendum of that date. It now comes before
milestone 3. It was "a finished run reads the same on any computer", and seeing a run still in
progress from another computer was not designed.)*

**For:**

- One copy of the tool on a computer serves several projects, each with its own board.
- Every computer that reads the forge sees each run: while it is under way, from its draft pull
  request, and after it ends, from its pull request (ADR-011).
- The forge is the only shared layer, and the tool has no server of its own (ADR-012).

Settings come in three layers:

- **The team's**, one set per project, committed in its home repository.
- **This computer's own**, in a file that never leaves it: its name, its checkouts and how many runs
  it takes at once.
- **The person's own**, on this computer or in a private repository of theirs.

How a run goes (each role's agent, model and effort, the level and the loop limits) has a team
default in the profile, and a person can override it for their own runs.

**Reached when:** two computers each serve two projects, and:

- **While it runs:** a run started on one computer shows on the other's board. It names who
  started it, on which computer, with which profile, and its state.
- **After it merges:** its record reads the same on both computers, with its steps in their final
  order, each with its attempts and what it spent, read from the pull request alone. Every state
  change a step went through stays in the local runs database and is deleted with the run's row
  at merge (ADR-011).
- **A changed setting:** a role's model changed as the team's default on one computer reaches the
  other through a merged pull request. One changed as a person's own does not.

**The order inside it:**

- **Settings first: the settings files and the list of projects, then profiles.** Everything else
  in this milestone reads them. #574, which lists several boards in today's settings file, comes
  before both.
- **The person's override and the page's two actions come after profiles**, since they edit
  what a profile holds.
- **Claude Code lists its own models (#256) before a person picks the models they offer (#345):**
  a list has to exist before a person can narrow it.
- **The draft opens early and names its computer before another computer draws it.**
- **What a step spent goes into its commit before a run's local record is let go**, or the cost is
  lost with the record.
- **One builder renders the record** for the board, the pull request and the run record page,
  before the final order of steps is drawn, so all three show the same run.

*(Proposed on 2026-10-22, for the owner to confirm: the milestone's cards that change only
settings, the settings page or the board run beside milestone 2's last cards. One that edits the
run engine waits its turn, as "How cards run side by side" says.)*

**Still not built: answering another computer's pause from this one, and a run's live transcript
seen from another computer.** ADR-012's addendum of 2026-10-22 lists them as open. Another computer
sees a run as of its last change of state.

## Beside the milestones

- **Working as a team** (ADR-012): claiming a card by assigning it, settings and profiles laid
  out as Claude Code's `.claude/` folder is but in the tool's own `.kncode/` folders, each person's
  own list of models, and contract tests for each agent connector. Its cards carry no milestone
  until the owner places them.
  *(Changed 2026-10-22: claiming, settings, profiles, each person's list of models, a person's own
  settings repository (#358) and working on one's own (#359) are now in milestone 4. The contract
  tests (#343) stay here.)*
- **Design-system cards** (KC-0NN, from the claude.ai design system) run beside the backend cards,
  in the order the design system gives them.
- **Code-health cards** (label `refactor`) run beside the backend cards, in the order their own
  "Run after" lines give, unless a milestone takes one: milestone 1 took #368 as its demo. One that
  edits the run engine or its tests waits for the engine refactor, as every such card does.
  *(Changed 2026-10-16.)*
- **"Test foundations"** (ADR-015) runs beside the milestones, as a GitHub milestone of its own.
  - **For:** the C# tests move to one stack (xUnit v3, Shouldly with its snapshots, NSubstitute, a
    fake clock), into folders that mirror the code, with shared builders, so a test states only what
    it is about and a failure says what broke. No test changes what it proves.
  - **Reached when:** epic #466's "Done when" holds; the epic holds its cards and their order.
  - **The order inside it:** the rules first (#455), then the move to v3 and to folders (#456),
    which runs alone because it moves nearly every test file. A feature card that adds or edits a
    file in the C# test project waits from #456's start until the epic's last stage has merged;
    one that touches no file there runs at any time.
- **"Plan stage"** (#95, #151) is not placed. The decisions of 2026-09-23 about it stand.
  *(They are in the addendum of 2026-10-13 below, 2026-09-23 decisions 1–4.)*

## How cards run side by side

- Cards that edit the same part of the run engine run one at a time; until the engine refactor
  splits them, the coordinator and the step runner are each one part. Cards that change only the
  screens, only the instructions given to agents (the prompts), or only the settings and the
  settings page, run beside them. *(Changed 2026-10-16: this said "Cards that edit the coordinator
  or the step runner". Changed 2026-10-23 by the owner: settings-only cards added, for milestone
  4's first stage.)*
- Running side by side never breaks the build. Two cards can each pass their own Check and still
  break `main` together, and nothing catches it today: Merge squash-merges the pull request as it
  stands, GitHub refuses only a text conflict, and the repository has no CI. So of two cards that
  ran side by side, the one that merges second is first brought up to date with `main`, and its
  build and tests are run again on the result. It merges only when they pass, and a failure is
  fixed on its branch, never on `main`. *(Added 2026-10-23 by the owner.)*
- Check each card's files against what is already running. The board page, the opened card and the
  run reader are shared often.
- Every card is read against `main` before it runs. Text a card dictates that was written before a
  later merge can undo that merge: #173's card would have reverted #219's Check rule, and review
  caught it before PR #258 merged. Compare dictated text with `main`.
- A pull request opened by a run is reviewed by the house rule until milestone 2 automates it.
  *(Changed 2026-11-01 by the owner, #552: milestone 2 has automated it. A run that holds the
  review block reviews its own pull request. The house rules in `AGENTS.md` are now a method a
  person invokes by hand, on any pull request they choose, a run's included; none is required to
  go through them.)*

## Addendum, 2026-10-13 — the decisions of 2026-09-23 and 2026-09-24, out of the archive

Decided by the owner on 2026-10-13: the archive is history and decides nothing, so the owner's
decisions of 2026-09-23 and 2026-09-24 are listed here with where each stands. Their wording stays
in `archive/IMPLEMENTATION_ORDER_2026-10-07.md`, which a citation of "decision N of <date>" still
means; this table is where to read whether it holds.

**Decided on 2026-09-23**

| # | Decision | Where it stands |
| --- | --- | --- |
| 1 | The sign-off is before the run, not inside it: a card is designed with an agent and signed off before it can run (#95) | Deferred to the plan stage; stands |
| 2 | The design is a run of its own: agent steps write a brief, each question is a person gate, the last gate is the sign-off | Deferred to the plan stage; stands |
| 3 | Signing off leaves a label on the card, and the board refuses Run without it | Deferred to the plan stage; stands. Until then the `ready to run` label is added by hand |
| 4 | The person presses Run; a sign-off does not start the work run | Deferred to the plan stage; stands |
| 5 | A stuck run waits for a person instead of ending | Replaced on 2026-09-24 by decisions 4, 6 and 7; now ADR-013 §6 and §8 |
| 6 | The reviewer is the other agent | Kept on 2026-09-24 (decision 5); now ADR-013 §4 |
| 7 | Review rounds: three by default, ending early | Replaced on 2026-09-24 by decision 3; now ADR-013 §6 |
| 8 | The first pass of #122 is the board picker alone | Replaced on 2026-09-24 by decision 8 |
| 9 | Pull-request comments are read, not answered | Deferred on 2026-10-04 with #147, its questions reopened there |
| 10 | Stop (#54) and resume (#74) are both in | Built; resume is Retry since #307 |

**Decided on 2026-09-24**

| # | Decision | Where it stands |
| --- | --- | --- |
| 1 | The review stage and choosing the model first; the plan stage later | Stands: the plan stage is not placed (above) |
| 2 | Two tiers: stages are a line, and a loop lives only inside a stage | ADR-008 §1 and §2. A person editing a started run's stages was withdrawn on 2026-09-27 (ADR-004) |
| 3 | The Review stage is a loop, bounded at five rounds | ADR-008 §3, replaced by ADR-013 §1 and §6 |
| 4 | The loop pauses for a person between steps, never inside one | ADR-008 §4 and §5; the pause is now ADR-013 §8 |
| 5 | The reviewer is the other agent; the fixer is the run's | ADR-008 §6, its "Who reviews" replaced by ADR-013 §4 |
| 6 | A failed Check is retried three times, then the run fails | Reversed on 2026-10-02 (#195); since 2026-10-13 there is no check loop (ADR-013 §1) |
| 7 | Land has its own small fallback loop | Built by #167; now ADR-013 §1 |
| 8 | Choosing the model is in this milestone | Built (#162, #163); the model belongs to the step (ADR-006) |
| 9 | The Plan stage stays as it is: one Plan step, and no plan loop | ADR-008, "Not now"; a Review before any Edit reviews the plan (ADR-013 §1) |
| 10 | Check stays after the review loop | Replaced by ADR-013 §1: the sealed review block tests first |
