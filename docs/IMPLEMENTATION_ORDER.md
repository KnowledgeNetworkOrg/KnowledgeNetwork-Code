# The implementation order — what to run next, and why

**Written 2026-09-20. A recommendation, not a decision.** The cards and the ADRs decide *what*
each piece does; this file only says *when* to run each one, and why. Where this file and a card
disagree, the card wins, and where the tracker's links and this file disagree, the links win —
they are kept current on GitHub.

## The order

1. **#143 — A step's words live in a file sealed by its commit.** The foundation below: it
   implements `docs/ADR-007-step-words-live-in-files.md` §1–§7 and gives every reader the files it
   needs. Nothing else in the review cluster can start until it is merged.
2. **#99 — An Edit step that follows a Review fixes what it reported.** Needs #143. Makes the
   second half of the writer/reviewer loop real: a Fix step is handed the plan and the review, and
   answers each Must fix finding by number.
3. **#102 — Review rounds are set in Settings.** Needs #99. Puts Review and Fix steps into a new
   run's list, one pair per round, with the count fixed when the run starts.
4. **#100 — The pull request shows what the last review found.** Needs #143 and #102. Puts the
   reviewer's verdict and Must fix findings where the person already looks.
5. **#144 — The draft pull request opens before the first review.** Needs #143, and #145 for its
   Approve path. Opens the draft early so the person has the branch in front of them; landing then
   marks it ready. Its per-step description updates reuse #100's section, so running #100 first is
   the cleaner order — a soft preference, not a hard block.
6. **#145 — The Approve kind: a run waits for a person and carries on.** Needs #143. The engine
   half of the gate #57 decided; it neither feeds nor waits on the review loop.
7. **#146 — A window on the run page answers a waiting run.** Needs #145. The primary entrance for
   the person's answer, writing through #145's endpoint.
8. **#147 — The tool reads the person's pull-request comments into the next step.** The second
   entrance. **Not ready for an agent** until its Open questions are answered.

The critical path is **#143 → #99 → #102 → #100 → #144**, with **#143 → #145 → #146** running
alongside it.

## Why this order

- **The files come first.** #99 and #100 both read a step's plan, review and reply out of files
  (#143). Built against commit bodies instead, that work would be thrown away — which is why
  ADR-007 was written before them.
- **The review loop before cancel and resume.** The owner decided on 2026-09-16 that review v1
  (#98, #99, #102, #100) is built before cancelling (#54) and resuming (#74) runs, and before the
  workflow editor (#77, #78). The tracker carries the first half: #54 is blocked by #102, and #74,
  #89, #90 and #91 sit behind it in turn.
- **The gate is parallel.** #145 and #146 need only the files from #143, so they can run whenever
  an agent is free.

## What is ready now, outside the cluster

- **Ready and independent:** #142 (a bug: the startup check and Settings say something that
  stopped being true); #86 (hide archived cards), then #87 (show the archived count) behind it;
  #85 (one copy of the tool uses the database at a time); #55, #41 and #42 (run lifecycle).
- **Behind the review loop:** #54 (blocked by #102) → #74 and #89 → #90 → #91.
- **Held by the same sequencing decision, but not yet wired:** #77 → #78, the workflow editor. The
  decision puts it after review v1; the tracker does not say so yet.
- **Needs a decision before an agent can run it:** #131, #122, #114, #111, #101, #95, #94, #147,
  #77, #59 and #57.
- **A spike, runnable any time:** #81.

## The links this order rests on

| Card | Gives | Waits on |
| --- | --- | --- |
| #143 | a step's words as a file, read out of its commit | — |
| #99 | a Fix step that answers a Review | #143 |
| #102 | Review/Fix pairs in new runs, from a setting | #99 |
| #100 | the last review in the pull request's text | #143, #102 |
| #144 | the draft pull request, opened early | #143 |
| #145 | the Approve kind: the run waits, then carries on | #143 |
| #146 | the window that answers a waiting run | #145 |
| #147 | the person's pull-request comments read into the run | a decision |
