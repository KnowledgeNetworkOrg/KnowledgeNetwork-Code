# The implementation order — what to run next, and why

**Written 2026-09-23 from an owner interview that day, and revised on 2026-09-24 from a second
one, re-ordered on 2026-09-30 after the wave 1 cards were audited, and re-ordered again on
2026-10-02 after eleven cards were decided and written to run, on 2026-10-04 when the
milestones moved to GitHub, on 2026-10-05 when the engine card went first, and on 2026-10-07
for where a run's record lives (the first dated section below).**
The order is a recommendation; the shape decisions below are the owner's. The cards and the
ADRs decide *what* each piece does; this file says *when* to run each one, and why. The decisions
are answers to questions the cards were waiting on — they are to be written into those cards and
ADRs, and until they are, this file is their home. Where this file and a card disagree about what a
piece does, the card wins once it carries the answer; where the tracker's links and this file
disagree, the links win.

The review cluster this file used to order is done: **#143, #99, #102, #100, #145 and #146 are
merged**, and so is #144, the draft pull request (PR #158). #147 was the one piece left from it; on
2026-10-04 it left the milestone (see that day's section). #57, the plan gate those cards were split from, is closed, and so
is #59, the review card; its remaining parts are the cards below.

## The milestone

**Narrowed on 2026-09-24: the review stage and choosing the agent and model come first; the plan
stage waits for the next milestone.** The end-to-end experience the milestone needs, run from the UI
and nothing else:

**pick the agent and the model → press Run → the review loop runs until a review is clean, and
pauses to ask when it is stuck → be pulled back in when a check keeps failing or the merge
conflicts → read the pull request → merge, and let the run go.**

Stop and resume are in. The agent belongs to a step. Until the design run lands in the next
milestone, cards are designed by hand, as they are today.

*2026-10-04: "with comments reaching the next step" left the sentence with #147; the person's
answers reach the run through the run page (#146, #153) and the loop's whole thread (#212).*

## Revised on 2026-10-07 — where a run's record lives

`ADR-011-a-runs-lasting-record-is-its-pull-request.md` makes GitHub the lasting record of a run and
deletes a run's row as soon as its pull request merges or closes. Five cards follow from it, none
of them in the milestone:

1. **#313** — each agent step's commit carries what it spent, as trailers.
2. **#302** — the pull request's description carries a run block a done card draws from.
3. **#90**, rewritten — a merged or closed pull request lets its run go, row included, at startup
   and on the board's poll. Then **#91**, revised to add the helpers it used to borrow from #90,
   and to release a finished run's working copy when it opened no pull request.
4. **#314** — one record builder that the block, the run record page and its cost table,
   and "Reading it back" render from. It needs #302 and #313 but not #90, and runs before or
   after it. Its trimming rules wait for the owner.

The first two go before #90 because a run whose row goes before them loses its cost and its board
drawing. #302 is already filed; the other four are new or rewritten and open with "Draft awaiting
the owner's review".

## Revised on 2026-10-05

**Merged since 2026-10-02:** #217, #197, #200, #195, #173, #167, #178, #204, #218, #219 and
#220. From that day's order, #183, #194, #196, #174, #94 and #172 remain, with #201, #89 and the
demo after them.

**The engine card goes first: #268.** The engine is the backend coordinator that walks a run's
steps and coordinates the agents, git, GitHub and the board around them. The owner wants it made
generic part by part, so that what it does can later be drawn as a graph. #268 builds the first
part: one shared model of a loop, so that the review, check and Land loops are three filled-in
copies of it instead of logic spread through the coordinator, the step runner, the pull-request
writer and the run page. Its first card changes nothing a person sees. The owner signed off its
design on 2026-10-05, and its first card is written to run (`ready to run`); the design, the save
rule and the roadmap moved to the card's design record comment. The roadmap lists the engine's later
parts; each is filed as a card only when its turn comes.

**#183 and #194 wait for #268, and their order is reversed** (owner, 2026-10-05). Both were written
against `c145eed`, before the check pause, the blocked Check and the Land loop, and both rewrite
the loop code #268 replaces, so each is rewritten against `main` after it. #194 now comes first,
because it carries the save rule #268 settles ("one decision, one write"), and #183's fixes build
on writes that no longer split. This replaces the order of items 15 and 16, and 2026-10-02's
"#183 before #194".

**What rides in which card:**

- **#268's first card** also carries #272 (a pause records the person's answer as a word, not a
  yes or no), #271 (the loop design records brought up to the code, except the save rule, which
  is recorded with #194 because #194 makes it true), and the written exception of #270 (a Land
  that had started, failed and is resumed lands without a fresh trial merge).
- **#194** also carries #280 (a step's history moves with the step when a step is put in front of
  it), #269's rule for where steps may be added or dropped, opening the draft pull request as "find
  or open" so that a retry after a crash adopts the draft it already opened, and a check that every
  outside action after a write is safe to repeat. After a restart it never starts a step by itself:
  a run whose next step is an agent's is marked interrupted, for the person to resume.
- **#270's fuller fix** (a resumed Land that had started is tested again) waits until #194 has
  made Land's outside work safe to repeat, and is reconsidered then.

**The order from here, one coordinator card at a time:**

1. **#268, first card, then its second** (the copies of loop knowledge removed). It starts only
   after PR #279 (#89, Discard) is merged or closed, and from `main` after it: both edit
   `RunCoordinator.cs`, `RunCoordinatorTests.cs` and `SqliteRunStore.cs`. #279 changes none of the
   loop code #268 replaces, and its database upgrade adds a column rather than a field inside a
   step, so #268's text holds once #279 is in.
2. **#194**, with #280.
3. **#183.**
4. **#196, #174 then #94, and #172**, in 2026-10-02's order and for its reasons.

#201 and the demo follow as item 17 and item 19 say. #251 (a reviewer's verdict by a button) is
still a draft awaiting the owner's review; it edits the step runner's verdict reading, which #268
also edits, so the two do not run side by side.

## Revised on 2026-10-04

**The milestones are on GitHub now.** "Review stage" is this milestone and "Plan stage" the next
(see "The plan stage, deferred to the next milestone" below). The GitHub milestone is the live list
of a milestone's cards; this file says the order to run them, and why. A card with no milestone is
not scheduled.

- **#147 left the milestone.** The owner's own steering is met by #146, #153 and #212. The card is
  reframed as *other people's* pull-request comments reaching a run, and parked with its questions
  open, the first being whose comments may steer an agent on a public repository. Decision 9 of
  2026-09-23 is deferred with it.
- **#251 joined the milestone:** a reviewer gives its verdict by pressing a button (ADR-010). It is
  a draft awaiting the owner's review, so it is not ready yet.
- **The `ready to run` label** marks a card the owner has signed off: its text holds every decision
  an agent needs. It is added by hand until the plan stage builds the sign-off that adds it
  (decision 3 of 2026-09-23). It says nothing about order; a card's "Run after" line still holds.
- **#55 is closed:** its three cards (#68, #69 and #70) are merged; #67 tracks what remains.

## Revised on 2026-10-02

**Merged since 2026-09-30:** wave 1 (#193, #199, #142 and #86), #87, then #189,
#212, #202 and #74 (resume, PR #222). From the order below, #167, #183, #194, #200, #201, #89,
#204, #147 and the demo remain.

**Eleven cards were decided by the owner and written to run:** #217, #197, #195, #173, #196,
#183, #194, #200, #94, #174 and #172. Each opens with "Draft awaiting the owner's review" and
stays in Backlog until the owner has read it. The design sessions this file listed as waiting
(#195, #196, #197) are held, and so are #172, #173 and #174, which were not ready. Three small
prompt cards were filed the same day: #218 (the card reaches the agent whole), #219 (the Check runs
the whole suite and the plan's `Verify:` commands) and #220 (a writer's comments say why). The
cards were written against `main` at `c145eed`, before #74 merged; #197 and #200 call #74 an open
pull request, and are read against `main` as every card is.

**What the cards themselves require.**

- #197 before #200 and #94: both build on its `RunOutOfAllowance` event.
- #200 before #94, and before #194: #94 frees #200's slots, and #194's startup visit must leave a
  queued run alone.
- #174 before #94: #94 measures silence in awake time through #174's `IMachinePower`. #174 needs
  nothing else. Asking Windows to keep the machine awake was tried on the owner's laptop and does
  not stop Modern Standby, so #174 only notices a sleep and says so.
- #195 before #173: #173 adds a second way into #195's pause. #195 also gives `PauseAt` the
  origin #167 needs.
- #183 before #194 (item 16), as before.

**Where they meet.** Nearly all of them edit `RunCoordinator.cs`, and six edit
`AgentStepRunner.cs` (#217, #197, #196, #183, #173, #172), so they run one at a time, each read
against `main` first. #218 and #220 edit only `AgentPrompts.cs` and its tests, so one of them
can run beside a coordinator card; among themselves, one at a time. #219 edits `AgentPrompts.cs`
too, and also the prompt builder in `AgentStepRunner.cs`, which hands the Check the plan, so it runs
beside a coordinator card only when that card leaves `AgentStepRunner.cs` alone. #219 also edits the
wave 2 bullet of 2026-09-30 below, which says to run the whole suite by hand.

**The order from here, one coordinator card at a time:**

1. **#217**: a good review is rejected and the run fails. It cost a run on 2026-10-01, and it is
   small.
2. **#197**: running out of allowance stops reporting the card as failed.
3. **#200**: the run limit, so the cards after it can be started together and queue.
4. **#195, then #173**: a Check that still fails after its last round pauses for a person; then
   a Check blocked by the machine pauses the same way.
5. **#167**: Land catches a merge conflict (item 14). It uses #195's `PauseAt` origin.
6. **#183, then #194** (items 15 and 16).
7. **#196**: a Fix with nothing to answer.
8. **#174, then #94**: a sleep is said; then a silent step is checked on, not killed on a timer.
9. **#172**: the cache folder's trust.

Beside any of them, one at a time: #218, #220; #219 only beside one that leaves
`AgentStepRunner.cs` alone. Item 17's #201, #89 and #204 follow as
item 17 says; #204 and #194 both tighten `SqliteRunStore.Update`, and whichever merges second keeps
both refusals.

## Revised on 2026-09-30

The four cards that run next were audited against `main` at `627f874` — by two independent reviewers,
then by hand — and rewritten so that an agent working from the text alone cannot deviate from them.
The order from here is two waves, with #193 as the gate between them.

- **Wave 1, started together: #193, #199, #142 and #86.** #193 (each step carries its origin) is the
  gate between the waves and is reviewed on its own. The other three share no production file with
  it, or with each other. The one file two of them share is `RunCoordinatorTests.cs`: #142
  appends two tests and #193 adds its tests elsewhere in it, so git merges them; if it reports a
  conflict, keep both sides. Start #193 first, and merge each card when it is clean and reviewed,
  not as a batch.
- **Wave 2, after #193 has merged** (items 13 to 17 below; #87, item 12, follows #86 during wave 1).
  Those cards are read again against `main` first, because #193 changes what several of them
  describe (the table below).
- **Four runs at once, and nothing capped them.** #200 is the cap and was not yet built when this
  order was written, and nothing resumes a failed run until #74. On 2026-09-26 five runs failed
  together when the allowance ran out. Wave 1 has the same shape, so a run that fails that way is
  run again; #199 and #142 are small, so that costs little. Wave 2 opens with #200 for this reason. *#200 was built on
  2026-10-03, PR #253.*
- **What holds the order together.**
  - #86 merges before #87, #89, #200 and #201 start: all four also edit `BoardPage.tsx`.
  - #199 merges before #167, #187 and #188 start: all four edit `AgentPrompts.cs`.
  - #193 merges before #74, #167, #183, #194, #201, #202 and #204 start: they edit the functions
    #193 rewrites, or the stored step it adds two fields to.
  - The Check already builds and tests only "the part of the repository this change touched", so
    the whole suite may never run in a run. From the moment #199 merges, a writer also runs only the
    narrowest test, and a card's own "Checking it" no longer makes it run the suite. So review
    #193's pull request and every wave 2 pull request by running the whole suite by hand; #199's
    card leaves that to the owner for any pull request whose risk is wide. Not needed once the
    Check runs the whole suite (#219).
- **Before #193 merges, and before the tool is restarted on its build,** finish or discard every
  run that is paused or failed partway through a loop. There is no database version change, so such a
  run's loop steps read as workflow steps afterwards and its pause is no longer recognised. A wave 1
  run that is paused at a Decide, or has failed inside a loop, is such a run.

What the audit changed in each card, in one line (the cards carry the detail):

- **#193:** a test name that would have failed `TestNamingTests`; `FixAfter` is left alone (setting
  the origin inside it would mark the Check loop's Fix as the Review loop's); `RemovingLoopStepsAfter`
  on a workflow step no longer drops every workflow step after it; "nothing else about the prompts
  changes" was false for an Edit after an Edit, and is now stated and tested; every loop test in
  `RunCoordinatorTests` has an exact `(Name, Origin, Round)` list.
- **#142:** the card said a run whose steps name opencode can start without Claude Code. It cannot
  unless the Run panel's agent is opencode; a start that names no agent is refused, naming `claude`.
  Decided: reword only. The check still looks for `claude` alone and does not block; #114 owns the
  rest.
- **#199:** the Check prompt does not own "the full suite", so the card stops claiming it; the rule
  beats a card's and a plan's own build and test commands; the Plan step is out of scope, so the
  card no longer promises to cut all of the 24 build-and-test runs #182 measured.
- **#86:** a false premise. GitHub already leaves archived items out of the board query (the default
  is `archivedStates: [NOT_ARCHIVED]`; on the organisation's Thesis project the query returns 46 of
  67 items, none flagged `isArchived`), so the card's "read `isArchived` and skip" was dead code. The
  card has the query say `[NOT_ARCHIVED]` outright. #87 is rewritten to count from an aliased
  `totalCount` (21 on that project) instead of counting what `ReadCard` skipped.

Cards to read again against `main` before they run, because of #193:

| Card | Why | What changes |
| --- | --- | --- |
| #74 | its header predates #190's merge, and its comment of 2026-09-26 says "loop marks" | re-check against `main`; resume reads a step's origin and round |
| #167 | its comment of 2026-09-26 says "#193's marks: loop `Land`" | `Origin = LandLoop`; its pause is an Approve step with that origin, and `PauseAt` must be given the origin; rounds read through `RoundIn(LandLoop)` |
| #183 | §2 and §4 move into #193 (its comment of 2026-09-26); its body still names `IsDecide`, `FixesSinceLastDecide` and "a mark" | keep §1, §2's last point, §5 and §6; drop the name-based recognisers |
| #194 | not yet written to run | write it against `main` after #193 |
| #195 | names `CheckLoop.FixesBefore`, which #193 deletes, and "the loop marks"; a design session | after the owner decides, rewrite against `GoesRound` and the origin |
| #196 | describes how a Fix finds what it answers, which #193 changes (`AnsweredBy`); a design session | after the owner decides, rewrite against `main` |
| #201 | copies the agent and model in the three functions and the stored step #193 changes | name the origin and round in the copy |
| #202 | says the database goes from version 2 to 3; it has been 3 since #190 and #193 keeps it | 3 to 4 |
| #204 | edits `SqliteRunStore.Update` and the `StoredRuns` test helper | run after #193 |

**The tracker's links win over this file, and among the cards it runs it has one:** #86 blocks #87.
The other links on these cards point at merged cards (#54, #70) or at #90, which this order does
not run. Not yet on the tracker, to be added as "blocked by": #74, #167, #183, #194, #201, #202 and
#204 by #193; #167 by #199; #89, #200 and #201 by #86.

## Revised on 2026-09-28

- **#193's loop marks are renamed a step's origin** (ADR-009 §6, addendum of 2026-09-28): every
  step has an `Origin`, `Workflow` for a step copied from the workflow, and a loop's steps also
  have a `Round`. The addendum records the round counting on across a Continue, so #193 no longer
  writes documents. The order is unchanged.

## Revised on 2026-09-27

- **#190 is merged** (pull request #203), and its fresh start dropped no runs. The two cards
  after it are filed: the loop marks are #193, and the stuck run is #194. The order is unchanged.
  #193's runnable text is written
  against `main`, with the owner's answers to its four questions; one of them, a round keeps
  counting across a Continue, amends ADR-009 §6's wording, and #193 records it there.
- **A started run's list belongs to the tool** (ADR-004, addendum of 2026-09-27). A person no
  longer edits the steps in a failed or paused run's remaining stages (decision 2 below); to
  change them, start a new run. The right was never built, so no card changes.

## Revised on 2026-09-26

- **The order from here is #190 → the loop-marks card (#193) → #74 → #183 and #167.** The owner's
  order. #74 comes after the loop marks, not straight after #190, so it resumes runs whose steps
  already carry their loop.
- **#190 also records where every step started, and three endings get words that say what
  happened** (`STEP_MOVES_SPEC.md`): `RequestFix` and `FixRequested` for a Check that goes round,
  and `Interrupt` and a new state, `Interrupted`, for the tool stopping. #74 resumes from the
  recorded starting point, and from `Interrupted` as well as `Failed` and `Cancelled`.
- **A stuck-run card follows the loop marks** (filed as #194). A run the tool stopped between two
  steps sits stuck, and ending it at the next start is only safe once a loop's added steps are
  written in the same move as the ending that decides them (`STEP_MOVES_SPEC.md` §4, C4). Nothing
  waits on it.
- **The runs that failed on 2026-09-26 were discarded,** so nothing waits for #74 to merge before
  #190's fresh start.

## Revised on 2026-09-25

- **#190 runs next, now that #54's pull request (#186) has merged.** It builds ADR-009's plumbing:
  - a step moves only as a table allows;
  - every move is recorded;
  - the database starts afresh, and the fifth stage is renamed Delivery.

  Nothing it does changes how a run behaves.
- **A follow-up card then carries ADR-009's loop marks:** a loop's steps carry their loop and
  their round, and the loops read those rather than the steps' kind, stage and name. It is the
  one card that changes how loops decide, so it is reviewed on its own.

  #183, #167 and #74 wait for #190 and for the loop marks, so they build on its marks and its
  record rather than on today's guesses (revised on 2026-09-26, above).
- **#54 no longer puts the card back** in the column it came from (item 7 below). A card only
  moves forward (#186).

## Decided on 2026-09-24

1. **The review stage and choosing the model first; the plan stage later.** The design run and its
   sign-off (#95, and decisions 1–4 of 2026-09-23) move to the next milestone. Those decisions
   stand; only their timing changes.
2. **Two tiers.** A run's stages are a line — Plan, PlanReview, Implementation, Review, Land (renamed
   Delivery by ADR-009) — and
   ADR-004 holds between them: no conditions, and a person may still edit the stages a failed or
   paused run has not entered (*withdrawn 2026-09-27: a started run's list is the tool's alone*).
   Inside a stage the tool decides what happens, and that is the only
   place a loop exists; a person does not author loops. ADR-008 records this, and every
   loop card cites it. It amends ADR-004, and VISION's "the human stands at the two ends of a run,
   never in the middle" (see 4).
3. **The Review stage is a loop.** Review → Fix, repeated, ending on a review with no Must fix (a
   PASS or a MINOR). It always ends on a Review, so no Fix goes unreviewed. The number of rounds
   is an upper bound, five by default, set on the step; it replaces the rounds number in Settings
   (#102). Each round is a fresh session judging the whole diff — no mailbox, and no conversation
   between agents.
4. **The loop pauses for a person between steps, never inside one.** It pauses when:
   - the reviewer or the fixer raises a flag: a category and one question. The categories are a
     conflict the two cannot resolve, a scope concern that blocks the card, an ambiguous card, a
     test whose contract would change, a clash with an ADR, a risky change, and nothing that could
     be verified;
   - the same Must fix comes back, so the loop is making no progress;
   - the upper bound is reached.

   At a pause the person answers and continues (the answer reaches every later round, and the
   count restarts), accepts the change as it is (the open findings go into the pull request's
   description), or stops the run (#54). The card is not edited at a pause: stop, edit the card,
   and start a new run. A scope observation that does not block goes into the pull request's
   description under "Noticed outside this card's scope"; the tool files nothing.
5. **The reviewer is the other agent; the fixer is the run's.** If the other agent is not set up,
   the reviewer is a fresh session of the same agent. The Run flow shows both choices, preselected
   this way, and a person may change either (#163). Nothing waits between steps: every step is a
   fresh session, so a choice names a program and a model, not a live session.
6. **A failed Check is retried three times, then the run fails.** The agent fixes and the Check
   runs again, at most three times; after that the run fails as runs fail today, and #74's resume
   continues it. It does not pause. *Noted 2026-09-26: a resume re-runs the failed Check on the
   same files, so it fails again; how such a run continues needs a design session
   (`STEP_MOVES_SPEC.md` §6, A4).* *Reversed 2026-10-02 (#195): after the third fix the run pauses
   at a Decide. Continue runs another round; Accept lands with the failing Check's words in the
   pull request; Stop cancels.*
7. **Land has its own small fallback loop.** Before land publishes, the tool tries merging the
   base branch in with git — locally, because GitHub's `mergeable` can still read "unknown" when
   asked. A conflict is resolved by the agent, which edits the files while git stays the tool's,
   and the Check runs again, at most three times — the number every automatic retry starts from
   (`LESSONS_FROM_OTHERS.md`) — and then the run pauses for the person (#167).
8. **Choosing the model is in this milestone.** This replaces decision 8 of 2026-09-23 (the board
   picker alone, and no model). A run's agent and model, and its reviewer's, are chosen in the Run
   flow. Claude Code offers its four aliases (`fable`, `opus`, `sonnet`, `haiku`); opencode offers
   whatever `opencode models` prints. The configured model is preselected, only the model is
   chosen (not effort or variant), and there is no Settings default (#162, #163).
9. **The Plan stage stays as it is.** One Plan step, and nothing reviews it. No plan loop is
   built: whether a card's plan is sound is checked on the card, before the run (#95). Once
   designed cards exist, the Plan step leaves the default workflow if it only restates them.
10. **Check stays after the review loop**, as #102 placed it, so the build and tests judge the
    final code. A fix the Check retry makes is not reviewed; that cost is accepted.

## Decided on 2026-09-23

1. **The sign-off is before the run, not inside it.** *Deferred to the next milestone on
   2026-09-24.* A card is designed with an agent and signed off before it can be run — #95, not an
   in-run gate. #145/#146 are not wasted: the window is where the design conversation is held, and
   the shape a paused run waits in.
2. **The design is a run of its own.** *Deferred on 2026-09-24.* Agent steps write a brief into the
   run's files and commits; each question-and-answer turn is a person gate answered in the window
   (#146); the last gate is the sign-off. The work run starts afterwards, with the brief as its
   first handover.
3. **Signing off leaves a label on the card.** *Deferred on 2026-09-24.* The tool adds it when the
   design is signed off; the board shows it and refuses Run without it. GitHub owns task state, so
   the fact lives there.
4. **The person presses Run.** *Deferred on 2026-09-24.* A sign-off marks the card ready; it does
   not start the work run.
5. ~~**A stuck run waits for a person instead of ending.**~~ *Replaced on 2026-09-24 by decisions 4,
   6 and 7:* the review loop pauses, a failed Check is retried and then fails, and a merge conflict
   is retried and then pauses.
6. **The reviewer is the other agent.** *Kept on 2026-09-24, with a fallback (decision 5).*
7. ~~**Review rounds: three by default, ending early.**~~ *Replaced on 2026-09-24 by decision 3:* a
   loop with an upper bound of five.
8. ~~**The first pass of #122 is the board picker alone.**~~ *Replaced on 2026-09-24 by decision 8:*
   the model is chosen too.
9. **Pull-request comments are read, not answered.** *Deferred on 2026-10-04 with #147, which is
   reframed as other people's comments; its questions are reopened there.* Everything written since the last step reaches
   the next agent step, quoted as the person's words and sealed like every turn; a failed read
   never blocks a step. The tool still posts nothing.
10. **Stop (#54) and resume (#74) are both in.**

## The order

1. **#162 — the tool lists each agent's models.** Claude Code's four aliases and what `opencode
   models` prints, behind `GET /api/agents`. Ready for an agent; nothing waits on it.
2. **#163 — Run asks which agent and model write, and which review.** The first beat of the demo,
   and every later run records what did the work. The reviewer is preselected as the other agent,
   or the same one when the other is not available. Needs #162.
3. **ADR-008 — loops live inside a stage.** Written with this revision
   (`ADR-008-loops-live-inside-a-stage.md`): the tiers, the review loop, its pauses, and the
   retries at Check and Land, with addenda in ADR-004 and VISION. Every loop card below cites it.
4. **#164 — the review loop.** Review → Fix until a clean review, at most five rounds set on the
   step, always ending on a Review. The rounds number in Settings goes, and the remark in
   `WorkflowSource` ("every round runs") stops being true. Needs ADR-008.
5. **#153 — the step after a gate is handed the person's answer.** The wire the pause's answer
   travels on. Needs #145 and #146, both merged.
6. **#165 — the loop pauses and asks.** The flags, the no-progress check and the upper bound pause
   the run at a Decide step in #145's waiting shape; the person continues, accepts, or stops.
   Needs #164 and #153.
7. **#54 — cancel.** Written to be run by the tool: a per-run cancellation source, the `Cancelled`
   words, and the card put back in the column it came from. Run **#160** first, or fold it in: it
   changes the same `Dispose`, `_stopping` and `StopAsync` code that the per-run source replaces.
   The pause's "stop" is this.
8. **#166 — a failed Check is retried.** At most three fixes and Checks, then the run fails. Needs
   ADR-008 and #164.
9. **#190 — a step's state moves only as a table allows, and every move is recorded.** ADR-009 and
   `STEP_MOVES_SPEC.md`: the checked moves, their record and each step's starting point, the words
   for three endings, the fresh start, and the Delivery stage. Needs #54.
10. **#193 — each step carries its origin, and a loop's steps their round,** and the loops read
    those instead of guessing (ADR-009 §6). Wave 1, the gate between the waves, reviewed on its
    own. Needs #190 and #206, both merged.
11. **#199, #142 and #86 — wave 1, beside #193.** They share no production file with #193 or with
    each other (see 2026-09-30). #199: the writer runs only the narrowest test that covers its
    change, once; before #167, #187 and #188. #142: two sentences on screen that stopped being true;
    the check still looks for `claude` alone. #86: archived cards are not drawn, and a finished card
    is archived from the board with one button; before #87, #89, #200 and #201.
12. **#87 — the count of archived cards, linking to GitHub.** As soon as #86 has merged, while #193
    is under review, and before #200 (same page). Rewritten on 2026-09-30 to count from an aliased
    `totalCount`.
13. **#200 — the person limits how many runs run at once, and the rest wait.** The first card after
    #193, so that #74 and #167 can be run together and queue instead of all starting. After #86 and
    #87 (same page). *2026-10-02: it now needs #197 first (see that day's section).*
14. **#74 and #167 — together, after #200; both read against `main` first.**
    - **#74 — resume from the step's recorded starting point.** This is how a failed, interrupted or
      cancelled run carries on, from the step's recorded starting point. Needs #190 and #193.
    - **#167 — Land catches a merge conflict.** A local trial merge of the base branch; the agent
      resolves, the Check runs, at most three times, then a pause. Needs #164, #165, #166, #190 and
      #193, and #199 merged first (`AgentPrompts.cs`).

    Both edit `RunCoordinator.cs`, in different functions: merge one, then bring the other up to it.
    *2026-10-02: #74 is merged; #167 follows #195.*
15. **#183 — a Decide pause keeps its record, and never strands a run or drops a person's step.**
    After #74 and #167, because it edits the pause and its resolution in the same functions. Needs
    #190 and #193; its §2 and §4 moved into #193, so the card is rewritten to what remains.
16. **#194 — a run the tool stopped between two steps is ended at the next start, not left
    stuck.** After #183, for the same reason. Its runnable text is written against `main` after #193
    (`STEP_MOVES_SPEC.md` §4, C4). Nothing waits on it.
    *2026-10-05: items 15 and 16 now follow #268, and #194 comes before #183 (see that day's
    section).*
17. **#201, #202 and #89 — the last group of wave 2.** Each read against `main` first, and none
    before #86 and #193. #201 (effort chosen where the model is) and #89 (Discard removes a run only
    after it has ended) both edit `BoardPage.tsx`, `RunModels.cs` and `runs.ts`, so not together;
    #202 (every agent step's cost and tokens in a table) edits the store and the step runner and can
    run beside either. #204 (a started step's fields change only by a recorded move) belongs here
    too, after #193.
18. ~~**#147, split into cards — pull-request comments into the next step.**~~ *Out of the
    milestone on 2026-10-04: reframed as other people's comments, and parked.*
19. **The recorded demo.** One real card end to end on the owner's repository: the agent and model
    chosen, the review loop ending on a clean review, a pause answered, the pull request merged.

The critical path is **#162 → #163 → #164 → #153 → #165 → the recorded demo**, with
**#160 → #54 → #190 → #193 → #74** alongside, and **#183 and #167** after #193. (*2026-10-04:*
#147, after #153, is out of the milestone.)

*2026-09-30: of the cards above, #193, #74, #183, #167, #147 and the demo remain; the rest are
merged. The order among them, and the cards added since, is items 10 to 19.*

## Why this order

- **Choosing comes first.** It is the first beat of the demo, and comparing runs needs to see which
  agent and model did the work.
- **ADR-008 before the loop cards.** A loop is the one thing ADR-004 forbade; without the two
  tiers written down, every loop card would be refused as a condition in disguise.
- **The loop before its pauses.** A loop with an upper bound is useful on its own; the pauses need
  #153's wire as well.
- **Stop and resume are fully written.** Both cards carry every decision an agent needs, so they
  are the safest way to keep a worker busy alongside #162 and #163.
- **#147 is an entrance, not the path.** It makes the pull request a conversation; the milestone's
  story works with it landed last. *2026-10-04: and now without it; it left the milestone.*
- **#193 is reviewed alone,** because it is the one card that changes how loops decide. The three
  cards beside it share no production file with it, so they cost its review nothing.
- **#200 opens wave 2** so the heavy cards after it queue instead of all starting at once, which is
  what failed on 2026-09-26.
- **One card at a time where two rewrite the same function.** #183 and #194 both change the pause
  and its resolution, and #167 adds a third loop to the same code, so #183 and #194 do not run
  beside #167 or each other.

## The plan stage, deferred to the next milestone

- **#95, split into cards** — the design run and the label that marks a card ready (decisions 1–4
  of 2026-09-23).
- **#151** — a question at a waiting gate, and how long a run may wait.
- **A PlanReview loop**, and a Plan step handed the review of its plan (decision 9).

## What is out of the milestone

- **#114**, except where it answers where the list of models comes from (decision 8).
- **The workflow editor** (#78, #77). The milestone's per-step agents come from the Run flow (#163),
  not from a person editing the list.
- **#111** — a check that fails after the pull request opens starting a new run.
- **#147** (*2026-10-04*) — other people's pull-request comments reaching a run; parked with its
  questions open.
- **#101, #94, #81, #131, #142, #85, #86, #87, #89, #90, #91, #55, #41, #42**, and the parked
  analyzers.
- Any step that has a condition (ADR-004), and any agent that touches GitHub (the agent edits
  files only).

*2026-09-30: #142, #86 and #87 are now in the order above (items 11 and 12), and #89 in item 17; #85
and #42 are merged.*

## Ready now, outside the milestone

- *Revised 2026-09-30.* #142, #86 and #87 are in the order above (items 11 and 12). #85, #42 and
  #70 are merged. #55 and #41 (run lifecycle) are as they were.
- Small cards filed from reviews, independent of the path: #178 (a failed Check's sentence says only
  FAIL), #179 (a step that names only a model can take an agent that doesn't offer it) and #189 (the
  instance lock mistakes any error opening its file for another copy). #178 edits the coordinator's
  Check code and its tests, so run it when no card that edits `RunCoordinator.cs` is running.
- *Revised 2026-10-02.* The design sessions on #195, #196 and #197 are held, and #172, #173, #174
  and #94 are decided too; all are written to run and ordered in that day's section. #198 (a step shows what it would have cost, display only) is the first of the five cost
  cards of 2026-09-26, of which #199 to #202 are ordered above; it is independent of the path.

## The links this order rests on

| Card | Gives | Waits on |
| --- | --- | --- |
| #162 | each agent's models, and whether it is available | — |
| #163 | the agent, model and reviewer chosen in the Run flow | #162 |
| ADR-008 | loops inside a stage, pauses between steps | — |
| #164 | Review → Fix until clean, at most five rounds | ADR-008, #102 (merged) |
| #153 | the person's answer handed to the next step | #145, #146 (merged) |
| #165 | flags, no progress and the upper bound pause the run | #164, #153 |
| #54 | cancel a running run | #102 (merged); #160 first, or folded in |
| #166 | three fixes after a failed Check, then the run fails | ADR-008, #164 |
| #167 | a merge conflict resolved three times, then a pause | #164, #165, #166, #190, #193; #199 merged first |
| #190 | checked, recorded step moves with their starting points, the new words, and the fresh start (ADR-009) | #54 |
| #193 | each step carries its origin and round, and the loops read them | #190, #206 (both merged) |
| #268 | one shared model for the review, check and Land loops; the engine's first part (with #272, #271 and #270's written exception) | #167 (merged); PR #279 merged or closed first |
| #194 | one decision, one write; the startup visit marks a run stopped before an agent's step interrupted, for the person to resume; with #280, #269's rule and "find or open" for the draft | #268, #200 (merged) |
| #270 | a resumed Land that had started is tested again before it lands | #194; a written exception until then |
| #74 | resume from the recorded starting point (merged) | #54, #190, #193 |
| #183 | a Decide pause keeps its record, and never strands a run or drops a person's step | #268, #194 |
| ~~#147 (split)~~ | out of the milestone on 2026-10-04; reframed as other people's comments | — |
| #199 | the writer runs only the narrowest test | — (merges before #167, #187, #188) |
| #142 | the startup sentence and the Settings note say what is true | — |
| #86 | archived cards hidden; a finished card archived from the board | — (merges before #87, #89, #200, #201) |
| #87 | the count of archived cards, linking to GitHub | #86 |
| #200 | a limit on concurrent runs; the rest wait | #197; #86 and #87 (same page); placed after #193 so that #193 is reviewed alone |
| #201 | effort chosen where the model is | #86, #193 |
| #202 | each agent step's cost and tokens in a table | #193 (same store; the version goes 3 to 4) |
| #89 | Discard removes a run only after it has ended | #86 (same page); placed after #193 with the rest of wave 2 |
| #204 | a started step's attempt, starting point and times change only by a recorded move | #193 (same store) |
| #217 | a review whose reply opens with a sentence before the verdict is read, not rejected | — |
| #197 | running out of allowance interrupts the step, to be resumed, instead of failing the card | — |
| #195 | a Check that still fails after its last round pauses for a person | — (gives #167 the origin `PauseAt` takes) |
| #173 | a Check the machine blocked pauses the same way | #195 |
| #196 | a Fix with nothing to answer stops failing on every resume | — |
| #174 | a step the machine slept through says so | — |
| #94 | a silent agent step is checked on, then stopped, counting awake time only | #197, #200, #174 |
| #172 | the person trusts a repository once, in Settings; until then the warning is a quiet note | — |
| #218, #220 | the card whole; comments say why | — (`AgentPrompts.cs`, one at a time) |
| #219 | the whole suite and the plan's Verify run | — (`AgentPrompts.cs` and `AgentStepRunner.cs`'s prompt builder, one at a time) |
