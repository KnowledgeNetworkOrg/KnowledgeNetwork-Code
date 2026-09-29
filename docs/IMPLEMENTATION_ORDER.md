# The implementation order — what to run next, and why

**Written 2026-09-23 from an owner interview that day, and revised on 2026-09-24 from a second
one.** The order is a recommendation; the shape decisions below are the owner's. The cards and the
ADRs decide *what* each piece does; this file says *when* to run each one, and why. The decisions
are answers to questions the cards were waiting on — they are to be written into those cards and
ADRs, and until they are, this file is their home. Where this file and a card disagree about what a
piece does, the card wins once it carries the answer; where the tracker's links and this file
disagree, the links win.

The review cluster this file used to order is done: **#143, #99, #102, #100, #145 and #146 are
merged**, and so is #144, the draft pull request (PR #158). #147 is the one piece left from it, and
it is in the milestone below. #57, the plan gate those cards were split from, is closed, and so
is #59, the review card; its remaining parts are the cards below.

## The milestone

**Narrowed on 2026-09-24: the review stage and choosing the agent and model come first; the plan
stage waits for the next milestone.** The end-to-end experience the milestone needs, run from the UI
and nothing else:

**pick the agent and the model → press Run → the review loop runs until a review is clean, and
pauses to ask when it is stuck → be pulled back in when a check keeps failing or the merge
conflicts → read the pull request, with comments reaching the next step → merge, and let the run
go.**

Stop and resume are in. The agent belongs to a step. Until the design run lands in the next
milestone, cards are designed by hand, as they are today.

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
   (`STEP_MOVES_SPEC.md` §6, A4).*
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
9. **Pull-request comments are read, not answered.** Everything written since the last step reaches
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
10. **#193 — each step carries its origin, and a loop's steps their round,** and the
    loops read those instead of guessing (ADR-009 §6). Needs #190.
11. **#74 — resume from the step's recorded starting point.** This is how a failed, interrupted or cancelled run
    carries on, from the step's recorded starting point. Needs #190 and #193.
12. **#183 — a Decide pause keeps its record, and never strands a run or drops a person's step.**
    Needs #190 and #193.
13. **#167 — Land catches a merge conflict.** A local trial merge of the base branch; the agent
    resolves, the Check runs, at most three times, then a pause. Needs #164, #165, #166, #190 and
    #193.
14. **#147, split into cards — pull-request comments into the next step.** Its open questions are
    answered in decision 9 of 2026-09-23. Needs #153.
15. **The recorded demo.** One real card end to end on the owner's repository: the agent and model
    chosen, the review loop ending on a clean review, a pause answered, the pull request merged.

The critical path is **#162 → #163 → #164 → #153 → #165 → the recorded demo**, with
**#160 → #54 → #190 → #193 → #74** alongside, **#183 and #167** after #193,
and **#147** after #153.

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
  story works with it landed last.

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
- **#101, #94, #81, #131, #142, #85, #86, #87, #89, #90, #91, #55, #41, #42**, and the parked
  analyzers.
- Any step that has a condition (ADR-004), and any agent that touches GitHub (the agent edits
  files only).

## Ready now, outside the milestone

- #142 (the startup check and Settings say something that stopped being true), #86 then #87
  (archive), #85 (one copy of the tool uses the database), and #55/#41/#42 (run lifecycle) — all
  independent of the path above.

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
| #167 | a merge conflict resolved three times, then a pause | #164, #165, #166, #190, #193 |
| #190 | checked, recorded step moves with their starting points, the new words, and the fresh start (ADR-009) | #54 |
| #193 | each step carries its origin and round, and the loops read them | #190 |
| #194 | a loop's added steps written with the ending that decides them; the startup visit ends a run stopped between two steps | #193 |
| #74 | resume from the recorded starting point | #54, #190, #193 |
| #183 | a Decide pause keeps its record, and never strands a run or drops a person's step | #190, #193 |
| #147 (split) | the person's pull-request comments in the next step | #153 |
