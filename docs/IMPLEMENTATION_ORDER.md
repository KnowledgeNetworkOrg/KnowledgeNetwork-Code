# The implementation order — what to run next, and why

**Written 2026-09-23 from an owner interview that day.** The order is a recommendation; the shape
decisions below are the owner's. The cards and the ADRs decide *what* each piece does; this file
says *when* to run each one, and why. The decisions are answers to questions the cards were waiting
on — they are to be written into those cards and ADRs, and until they are, this file is their home.
Where this file and a card disagree about what a piece does, the card wins once it carries the
answer; where the tracker's links and this file disagree, the links win.

The review cluster this file used to order is done: **#143, #99, #102, #100, #145 and #146 are
merged**. #147 is the one piece left from it, and it is in the milestone below.

## The milestone

The end-to-end experience the thesis needs, run from the UI and nothing else:

**pick the agent → design the card with an agent and sign it off → press Run → up to three review
rounds, ending early on a clean review → be pulled back in when a check fails or findings remain,
and when a merge conflict appears → read the pull request, with comments reaching the next step →
merge, and let the run go.**

Stop and resume are in. The agent belongs to a step; the workflow names one per step for now.

## Decided on 2026-09-23

1. **The sign-off is before the run, not inside it.** A card is designed with an agent and signed
   off before it can be run — #95, not an in-run gate. #145/#146 are not wasted: the window is
   where the design conversation is held, and the shape a failed run waits in. #57 has no work
   left of its own beyond #153.
2. **The design is a run of its own.** Agent steps write a brief into the run's files and commits;
   each question-and-answer turn is a person gate answered in the window (#146); the last gate is
   the sign-off. The work run starts afterwards, with the brief as its first handover.
3. **Signing off leaves a label on the card.** The tool adds it when the design is signed off; the
   board shows it and refuses Run without it. GitHub owns task state, so the fact lives there.
4. **The person presses Run.** A sign-off marks the card ready; it does not start the work run.
5. **A stuck run waits for a person instead of ending.** An unresolved Must fix finding after the
   rounds, or a failed Check, parks the run: the gate's waiting shape, the person's sentence
   reaching the run through #153, and #74's resume continuing it. A merge conflict at push or land
   is detected and reported in a sentence. This is the milestone's one new mechanism and it needs a
   short ADR. **No step gains a condition** — ADR-004 stands.
6. **The reviewer is the other agent.** The workflow names agents per step; review steps take the
   opposite of the run's chosen agent. The workflow source must see the run's agent to do this.
7. **Review rounds: three by default, ending early.** A review with no Must fix finding (a PASS or
   a MINOR) ends the loop; the remaining Review/Fix pairs are skipped.
8. **The first pass of #122 is the board picker alone.** A run-level default chosen in the Run
   flow; no Settings default and no model choice. The agent belongs to a step (ADR-006).
9. **Pull-request comments are read, not answered.** Everything written since the last step reaches
   the next agent step, quoted as the person's words and sealed like every turn; a failed read
   never blocks a step. The tool still posts nothing.
10. **Stop (#54) and resume (#74) are both in.**
11. **#144 rides with PR #158.** It lands on its own; the milestone plans around it and only picks
    it up if it stalls.

## The order

1. **#122 — the agent picker on the board.** A field in the start request and a control in the Run
   flow; the API already refuses an unknown agent in a sentence. Nothing waits on it, and it is the
   first beat of the demo.
2. **#153 — the step after a gate is handed the person's answer.** The wire under every
   person-shaped thing in this milestone: the design run's question-and-answer turns, and the
   parked failure. Needs #145 and #146, both merged.
3. **#95, split into cards — the design run and the ready label.** The heart of the thesis story.
   Its open questions are answered above; rewrite it as briefs and run them. Needs #153.
4. **Review rounds end early, and default to three.** A small engine policy over the pairs #102
   generates: a review with no Must fix ends the loop, and the remaining pairs are skipped. The
   default changes in `ReviewOptions`; the remark in `WorkflowSource` ("every round runs") stops
   being true.
5. **#54 — cancel.** Written to be run by the tool: a per-run cancellation source, the `Cancelled`
   words, and the card put back in the column it came from.
6. **#74 — resume from the last checkpoint.** Needs #54. This is also how a parked failure carries
   on.
7. **A failed run waits for a person.** A new card and a short ADR: on a failed Check or an
   unresolved Must fix the run does not end — it waits, the person's sentence reaches the run, and
   #74's resume continues it. Needs #74 and #153.
8. **#147, split into cards — pull-request comments into the next step.** Its open questions are
   answered above. Needs #153.
9. **#144 — the draft pull request.** In flight as PR #158; floating, not on the path.
10. **The recorded demo.** One real card end to end on the owner's repository: the design and its
    sign-off, the run with three rounds ending early, a parked failure answered, the pull request
    merged.

The critical path is **#122 → #153 → the #95 cards → rounds ending early → the failed-run wait →
the recorded demo**, with **#54 → #74** alongside (the failed-run wait needs them) and **#147**
after #153. With one agent, run the design cards before cancelling and resuming: the owner's
2026-09-16 order kept #95 ahead of them, and nothing on the critical path needs #54 first.

## Why this order

- **The answer wire first.** #153 carries both the design interview and the parked failure; the two
  most person-shaped pieces cannot work without it.
- **The design before the run.** A brief signed off before any code is written is the point of the
  thesis experience; the work run then starts from a card that cannot be misread.
- **The rounds change is a policy, not a feature.** The pairs are generated, the ending rule is the
  engine's, and the default is one line: no new kind, no new screen.
- **Stop and resume are fully written.** Both cards carry every decision an agent needs, so they
  are the safest way to keep a worker busy while the design cards are written.
- **#147 and #144 are entrances, not the path.** They make the pull request a conversation; the
  thesis story works with either landed last.

## What is out of the milestone

- **#114**, and the parts of #122 that wait on it — a Settings default and the model choice.
- **The workflow editor** (#78, #77). The milestone's per-step agents come from the workflow
  source, not from a person editing the list.
- **#111** — a check that fails after the pull request opens starting a new run. The parked failure
  is this milestone's answer to the same moment.
- **#101, #94, #81, #131, #142, #85, #86, #87, #89, #90, #91, #55, #41, #42, #151**, and the parked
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
| #122 | the agent picker in the Run flow | — |
| #153 | the person's answer handed to the next step | #145, #146 (merged) |
| #95 (split) | the design run, and the label that marks a card ready | #153 |
| rounds ending early | three rounds by default, ending on a review with no Must fix | #102 (merged) |
| #54 | cancel a running run | #102 (merged) |
| #74 | resume from the last checkpoint | #54 |
| a failed run waits | a parked run and the sentence that continues it | #74, #153 |
| #147 (split) | the person's pull-request comments in the next step | #153 |
| #144 | the draft pull request, opened early | PR #158, floating |
