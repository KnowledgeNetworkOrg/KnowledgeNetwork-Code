# ADR-014 — A conflict judge watches each run, records what goes wrong, and may ask a person

The idea and its rules are the owner's, given on 2026-10-13 in answer to an audit of ADR-013 that
found more edge cases than a record can settle by reasoning (quoted under "The owner's decision").
The rest was settled by the writer the same day, so the cards can be written; it is listed under
"Settled while writing this record", and the owner may change any of it by an addendum. Status:
**accepted once its pull request merges. Not built; its cards are filed after it merges.**
*(Changed 2026-11-01, #552: accepted, merged in PR #425, and built by #432, #433 and #434, with
#443 and #444; see "Built today, and what waits".)*

## In short

- **An agent that is not one of the run's steps** reads the run's record at fixed moments and judges
  it against a list of situations that go wrong.
- **What it sees is written into one folder on the machine,** one file per session with fixed
  fields, so how often each situation happens can be counted, by level, model and repository,
  rather than argued.
- **It may ask the person,** by pausing the run between two steps with an ordinary decision. Every
  question it asked, and the answer, is written into the run's pull request. *(Narrowed
  2026-10-14 by ADR-013's addendum of that date on posting reviews: so is a short paragraph on how
  the run's reviews went.)*
- **It never edits, never answers a decision, and never decides for the person.**

## The owner's decision

In the owner's words, 2026-10-13:

- "design a new agent, that will judge the situation on the side, and write down the conflicts in a
  centralized conflict report folder, where we can analyze these with data collection, rather than
  reasoning it out. we can find distribution of the problem as well that way."
- "These considerations on edge cases will become that agent's judgement criteria."
- "this agent reserves the right to escalate to a human, and records as well to local folder, and
  include the escalation as part of the issue's PR."

## Words used here

- A **situation** is one occurrence, in a run, of something the rules did not foresee or foresaw
  badly: a loop going round in a way its count misses, a reader that edited code, two findings that
  are one.
- A **criterion** is one row of the judge's list: a kind of situation to look for (§3).
- A **session file** is the file the tool writes for one judge session, holding the situations it
  named, possibly none (§4).
- A **question** is the judge asking the person, as a decision (§5).
- The **record** is what the tool keeps about a run: its steps and their moves, verdicts, the
  findings ledger, counts, costs, decisions and answers, and the words files (ADR-002, ADR-007,
  ADR-009, #213).

## The problem

- **The audit of ADR-013 (2026-10-13) found about two dozen gaps.** Some are rules the code needs
  before it can be written, and ADR-013 settles them. Others are judgement calls: how often a
  reviewer raises an open finding again in new words, whether a count that creeps down one finding
  at a time is real work or an agent going round, whether two reviewers are in a stand-off. Each can
  be argued either way on paper; real runs can answer them.
- **Nothing reads across a run for patterns, and nothing collects them across runs.** Each step is
  recorded, but no one looks at the whole until the owner reads the pull request.
- **A loop's measures are counts** (ADR-013 §6). A run can be stuck, or doing something it must not,
  in a way no count shows.

## The decision

### 1. What the judge is

- **One agent session at a time, with its own pick** of agent, model and effort, set in Settings. The
  tool reads it when a run starts and stores it on the run, as it does the run's three picks, so it
  does not change during a run. A run started before the judge existed has no judge.
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: the pick has a team default in the
  profile, which a person may override, "off" included.)*
- **It is not a step in the run's list.** The list stays the person's line plus what loops add
  (ADR-004, ADR-008), and a judge that failed would otherwise fail the run. Each of its sessions is
  recorded on the run beside the steps: when, at which moment, what it named, what it cost. The
  run's page shows them; the board's list of steps does not.
- **It reads, and is told never to edit.** It is handed a copy of the record and the change made so
  far, as files in a folder of its own outside the run's working copy, and runs with the same
  isolation as every agent (ADR-010). Agents run with their permissions bypassed, so not editing is
  an instruction, not a lock: the tool checks the run's working copy after each judge session, and
  any change is committed apart and named, as a reader's is (ADR-013 §5), and recorded as a
  `reader-edited` situation. After a run has succeeded, nothing is committed after Land: the change
  is only recorded.
- **Its answers are presses** (ADR-010), served at a private address for each session as a step's
  are:
  - `report_situation`, naming a criterion and what it saw, quoting the record;
  - `ask_person`, naming a criterion and one question;
  - `done`, once, at the end, whether or not it named anything.

  Nothing is read from its prose. *(Narrowed 2026-10-14 by the addendum of that date: a fourth
  press, `still_open`, when it reads a person's answer.)* *(Narrowed 2026-10-14 by ADR-013's
  addendum of that date on posting reviews: a fifth, `summarize_reviews`, in each session at the
  arrival at Land that publishes.)*
- **Its cost counts** toward the run's total and its cost ceiling (ADR-013 §7), and is shown apart
  from the steps' cost. The ceiling never holds back a judge session. *(The cost ceiling is parked,
  2026-10-13: ADR-013's addendum of that date on the cost ceiling.)* *(Withdrawn 2026-12-09 by the
  owner, #859: ADR-013's addendum of that date; a judge session's cost is recorded on its row and
  shown on the page, and is added to nothing, since #411's total covers the steps only.)*

### 2. When it runs

- **After every loop round,** once the tool has worked out what follows the round, and before
  anything follows it, a decision the round added included. That is where a stuck loop shows.
- **Once before Land publishes,** at the arrival at Land that publishes (its trial merge clean, or
  the person continued without resolution), over the whole run. *(Narrowed 2026-10-14 by
  ADR-013's addendum of that date on posting reviews: each session at this arrival, the one that
  reads the person's answer included, also writes the short paragraph posted with the run's
  reviews.)*
- **When a run succeeds, and each time it fails,** to record only: nothing is left to pause. Not
  after a Cancel or a Discard, which ask for nothing more to be spent. *(Narrowed 2026-10-14 by the
  addendum of that date: a failed run's held locked files stay unpublished, and its Retry carries
  them to the next moment.)*
- **It runs between two steps, while nothing else runs.** So a person is still asked between two
  steps, never inside one (ADR-008 §5), the tool's one write per decision holds, and no two agents
  run at once except a round's two reviewers (ADR-013 §5).
  *(Narrowed 2026-10-14 by the addendum of that date: also after each answer to a pause that
  carried a reviewer's or the judge's question; and the tool pauses at these moments for held
  locked files even when no judge runs.)*

### 3. What it judges: criteria, fixed in code

- **A criterion is a row fixed in code,** like a level (ADR-013 §3): an ID, one sentence of what to
  look for, and where in the record it shows. A row is added by a card, from what the reports show.
- **It records what a loop already pauses on too,** so the folder holds the whole spread, not only
  what the measures miss.
- **The judge is handed the tool's own numbers** (the loop's count and low, its rounds without
  progress, the run's cost, the steps that reported no cost) and reads facts the tool can check
  from the record, rather than guessing them. *(Withdrawn 2026-12-09 by the owner, #859: the
  addendum of that date; the judge is handed no cost, and its numbers are the four the tool keeps.)*
- **The first list**, from the audit:

| ID | What it looks for |
| --- | --- |
| `reworded-repeat` | a new finding that restates an open or dropped one under a new ID |
| `stuck-open` | a finding the code has fixed, kept open by the reviewer that raised it |
| `unmerged-duplicate` | two findings about one problem, not marked as duplicates |
| `claimed-fixed` | a Fix said "fixed", and the next review raises the same problem |
| `failure-returns` | a Check failure that an earlier Check had cleared fails again |
| `verdict-contradicts` | a verdict at odds with the same reviewer's findings, such as PASS with an open Must fix |
| `flag-again` | a flag raised again in the same category after the person answered it |
| `base-keeps-moving` | the same files conflict again at Land |
| `nothing-to-fix` | a Fix answered "nothing to fix" while findings it should fix were open |
| `stand-off` | two reviewers holding opposite answers on one finding for two rounds or more |
| `slow-progress` | a loop that keeps making progress one finding at a time while its cost grows |
| `back-and-forth` | the review block went back from its reviews to its tests twice or more (ADR-013 §1) |
| `reader-edited` | a Review, a Check or a judge session changed a file other than its own words file |
| `out-of-scope` | the change edits what the card does not ask for, and no agent flagged `scope` |
| `no-cost-figure` | agent steps that reported no cost, so the ceiling cannot hold |
| `rule-gap` | the run reached a state no record says how to handle |
| `other` | anything else, with a proposed name for a new row |
| `judge-did-not-run` | written by the tool, not the judge: a session that failed, went silent or never pressed `done` |

*(Narrowed 2026-10-14 by the addendum of that date: `stand-off` holds from the first round in
which two reviewers hold opposite answers on one finding, not only after two.)*

*(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; the row `slow-progress` above
loses its cost clause and `no-cost-figure` is removed. `slow-progress` reads
"a loop that keeps making progress one finding at a time", and the judge's numbers are the four the
tool keeps.)*

### 4. Where reports go

- **One folder for the machine:** `conflict-reports`, beside the tool's own record, in
  `%LOCALAPPDATA%\KnowledgeNetwork-Code\` (where `runs.db` lives). Every repository and every run
  reports into it.
- **One session file per judge session, written by the tool from the presses;** the judge writes no
  file. A session that named nothing still writes one, so the counts have a base. Plain JSON, with a
  format version and fixed fields:
  - when; the repository, card and run; the judge's agent, model and effort;
  - the moment (§2), and the step, loop and round it followed;
  - the run's level and its three picks;
  - the tool's own numbers at that moment (§3);
  - each situation named: its criterion's ID, or `other` with the proposed name; what the judge saw,
    with the evidence quoted, since the run's record may not outlive the run; and whether it asked.

  A field whose rule is not built yet (a level, the count) stays empty until its card is built.
  *(Narrowed 2026-10-14 by ADR-013's addendum of that date on posting reviews: the paragraph a
  session hands with `summarize_reviews` is kept on the run, not written to the session file.)*
- **Files are only added,** never edited or removed by the tool.
- **The folder stays on the machine** (ADR-012): it is not in any repository and not shared.
  Reports quote the record, which may quote code.
- **Counting comes first as plain files:** a script can count them by criterion, level, model and
  repository. A page that shows the spread is later (Not now).

### 5. When it asks

- **It may ask about any situation it names,** which is the owner's "right to escalate to a human".
  It is told to ask when it judges that the run would otherwise spend effort that cannot lead
  anywhere, or has done something the rules forbid, and is handed its earlier questions in this run
  and their answers, so it does not ask the same again without something new. *(Narrowed
  2026-10-14 by the addendum of that date: a question the person's answer left unanswered is asked
  again, with no limit, until it is answered or the person continues without resolution.)*
- **The question is a pause outside a loop** (ADR-013 §8): an ordinary decision with the three
  choices, sitting before the next step and carrying no loop. When the round already added a decision
  of its own, or the cost ceiling would hold back the next step, the question rides in that one
  decision, and the person answers once (ADR-013 §8). *(Withdrawn 2026-12-09 by the owner, #859: the
  addendum of that date; "or the cost ceiling would hold back the next step" is withdrawn, so the
  question rides in the round's decision when there is one.)* *(Narrowed 2026-10-13 by ADR-010's addendum
  on locked files: the question never rides in a locked-files decision, which comes first and
  alone.)* *(Reversed 2026-10-14 by the addendum of that date: each held locked file is one more
  concern in the same pause, and a question the answer leaves unanswered is asked again.)*
  - **Continue with feedback** goes on; the words reach later agent steps, and the count of the loop
    it sits in starts again (ADR-013 §6). *(Narrowed 2026-10-14 by the addendum of that date: not
    when the pause is asked again, nor when it carried only held locked files.)*
  - **Continue without resolution** ends a loop only at a step that loop added, and never skips a
    step the workflow placed (as ADR-013 §7).
  - **Pause run** rests the run.
- **Every question goes into the pull request's description,** under "Raised by the conflict judge":
  the question, what it saw, and the person's answer. The situations it only recorded up to Land are
  counted there in one line, not listed; what the session after a run succeeds records stays in the
  folder.

### 6. When the judge fails

- **A judge that fails, goes silent, or never presses `done`** is logged, and its session file holds
  `judge-did-not-run`. The run goes on. The judge never fails, stops or holds up a run beyond its own
  session. *(Narrowed 2026-10-14 by the addendum of that date: a judge that fails while reading an
  answer counts every question as answered.)*
- **A Retry of the run does not repeat judge sessions that already ran.** When the tool stops while
  the judge runs, that session is dropped, not run again; the next moment runs the judge as usual. *(Narrowed
  2026-10-14 by the addendum of that date: a dropped session that was reading an answer counts
  every question as answered, and the pull request says the answer was not read.)*

## Where it fits

- **It narrows:**
  - ADR-013 §8's pauses outside a loop: the judge's question is one of them (ADR-013 says so).
    Through it, ADR-008 §5's reasons for a pause, its 2026-09-25 addendum's "a Decide step with a
    loop", ADR-009 §6's list of origins, `STEP_MOVES_SPEC.md` §2's Pause and Resume rule, and
    `VISION.md`'s "asked between two steps only where a loop pauses". Each is marked where it stands,
    or listed in ADR-013.
  - ADR-010 §2, a button "at a private address for each step": also for each judge session.
- **It keeps** ADR-004's list, ADR-008 §5's "asked between two steps, never inside one, and no
  machine answers", ADR-010's presses, and ADR-012's local record.

## Built today, and what waits

Nothing is built. The cards, filed after this merges:

1. **The judge records:** its moments, its folder and session files, `report_situation` and `done`,
   and the rows the record already holds today, so it collects data from today's runs before the
   fixed limits go. It waits for the button server (#251) and the always-kept cost total (#411).
   Rows that need the findings ledger wait for #213. *(Narrowed 2026-10-14 by ADR-013's addendum
   of that date on posting reviews: the paragraph's press, `summarize_reviews`, is built by
   whichever of this card and #421 merges second.)*
2. **The judge asks:** `ask_person`, its decision, and the pull request's section.
3. **The ledger's rows,** after #213.

The first card comes early in milestone 2, so the counts exist before the rules they test are
built.

*(Changed 2026-11-01, #552, as milestone 2 closes: all three are built. The judge records is #432,
the judge asks and the one pause that carries every concern is #433, and the ledger's rows are
#434. Asking again until each concern is answered is #444, and a held locked file that only stops
publishing is #443. The always-kept cost total (#411) was not waited for: it is parked with all
cost work in #438.)*

*(Changed 2026-12-09 by the owner, #859: #438 is cost reporting only, and #411 is its reporting
card. It no longer waits for the conflict judge, nor the conflict judge for it.)*

## Settled while writing this record

The owner decided the judge, its folder, counting rather than arguing, the audit's edge cases as its
criteria, its right to escalate, and the escalation in the pull request. The writer settled:

- **Its own pick in Settings,** stored on the run when it starts, a cheap model by default (§1).
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22, as §1 is.)*
- **The ceiling never holds back a judge session,** though its cost counts (§1).
  *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; there is no ceiling to hold
  one back, and its cost counts toward nothing.)*
- **The tool checks the working copy after a judge session,** and treats a change as a reader's
  (§1).
- **It is not a step** (§1).
- **Its three presses,** `done` included, and its isolation (§1). *(Narrowed 2026-10-14 by the
  addendum of that date: a fourth, `still_open`.)* *(Narrowed 2026-10-14 by ADR-013's addendum of
  that date on posting reviews: a fifth, `summarize_reviews`.)*
- **Its moments:** after every loop round, once at the arrival at Land that publishes, and when a run
  succeeds or fails, not after a Cancel or a Discard (§2).
- **The first list of criteria** and its wording (§3).
- **One session file per session,** its fields, and where the folder is (§4).
- **When it is told to ask,** and that it is handed its earlier questions; the owner set no limit,
  so none is set (§5).
- **Its question shares one decision** with any other reason at the same place (§5).
- **Only the questions are listed in the pull request;** what it only recorded is counted in one line
  (§5).
- **A failed judge is recorded and ignored** (§6).

## What it costs, honestly

- **A session after every round,** on a cheap model by default. It counts toward the run's cost,
  and the ceiling does not hold it back.
  *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; its cost is recorded on its
  row and shown on the page, and is added to nothing.)*
- **A report is a model's judgement,** evidence to count rather than fact. The fixed rows, the
  quoted evidence and the tool's own numbers keep each one checkable.
- **A new kind of thing beside the steps.** The run's page needs a place for it, and the store a row
  for it.
- **One more pause a person may be asked.**

## Considered, and not taken

- **Settling every edge case on paper.** The audit showed the list grows faster than it is settled;
  counts decide which matter.
- **The judge as a step in the list.** It would add a step to every round, and its failure would
  fail the run.
- **The tool's own code only, with no agent.** The tool already measures counts and hands them to
  the judge, but a restated finding, a stand-off or a change out of scope needs reading.
- **A shared folder from the start, in a repository.** The record stays local until a shared layer
  exists (ADR-012); the pull request already carries every question asked.
- **A judge that ends or changes a run itself.** No machine decides for the person.

## Not now

- **A page that shows the spread of reports.**
- **Sharing reports across machines.**
- **Changing a rule because of the reports.** A rule still changes by a record and a card.
- **The judge reviewing the code itself.** That is the reviewers' job.

## Still open

- **The judge's default model.** A small, cheap model is the aim; which one is picked when the first
  card is written.

## Addendum, 2026-10-14 — one pause holds every concern, and is asked again until each is answered

Decided by the owner on 2026-10-13 and 2026-10-14, in answer to how a run asks when more than one
thing wants the person: "I think we should let reviewers aggregate, therefore if they disagree the
judge agent can flag it, same with the locked files, the judge agent should flag it"; "let's add a
judge loop, where if there is still concerns unanswered, it pauses again"; "we should go without
re-ask limit for now, but explicit answer ends it should be allowed"; for the locked-files
decision, "let's join it with judge agent", answering whether a held file keeps its own stop
directly after the step or joins the round's one pause; and, offered three ways to hold a change
the run goes on past (keep the branch off GitHub until the answer, set the file aside on the
machine so later steps never see it, or push it and gate publishing), "having a merge gate taking
over the responsibility makes more sense here". So the owner decided: the reviewers' questions and
the held locked files go into one pause with the judge's, so a held file no longer stops the run
directly after its step; a held change is pushed like any other, and only publishing waits for the
person's answer; a disagreement between reviewers and a held file are the judge's to flag; the run
pauses again while a concern is unanswered, with no limit; and an explicit answer ends it. Asking
one agent's question at a time was considered and not taken: a person would stop several times in
a row at the same place. Keeping the branch off GitHub and setting the file aside were the two
ways not taken. Keeping it off GitHub for a CI workflow alone was proposed afterwards and dropped,
"Let's drop it" (the owner, 2026-10-14), as this repository has no workflows; what that leaves open
is below. The rest is the writer's, listed at the end. It narrows §1, §2, §3, §5 and §6 here;
ADR-013 §5, §6, §8 and §10; ADR-008 §5; ADR-009 §6; VISION's addendum of 2026-10-13; and ADR-010's
addendum of 2026-10-13 on locked files. It reverses that addendum's narrowing of ADR-003 §1: a held
commit is pushed as it finishes.

- **One pause, every concern.** A pause between two steps carries every concern that falls there,
  each listed apart with an ID of its own: the loop's own reason, each reviewer's question (one
  decision per round, as ADR-013 §5 already has it), the judge's questions, and each held locked
  file. The person answers once. A disagreement between the two reviewers is the judge's to name
  (`stand-off`, §3), from the first round it shows in, not a pause of its own.
- **Locked files join it, and the gate is publishing.** The tool still finds held files in
  deterministic code at each agent step's commit and names them in its `Held` trailer (ADR-010's
  addendum on locked files). What changes:
  - **which list:** every check reads the list as the run's base has it (its starting commit, or
    the base it last merged in), with the changes to the list the person Allowed, and never with a
    held change to it: a held edit to the list unlocks nothing for the steps after it. A file listed
    as named by the card is held only when the card does not name it;
  - **a locked file's allowed version** is the file as the base had it when the run last merged
    the base in (its starting commit until a Resolve merges a newer base), with the changes the
    person Allowed applied to it. Every check below compares a file's content with it: Land's
    check and Drop, which restores it. A base merge's own change is in
    that version, so it is never held, and the base moving on without the run holds nothing.
    When the Allowed changes do not apply to a newer base, the allowed version is the base's version
    alone, and the earlier Allow no longer counts: the run's file differs from it, so it is held
    like any other, and the pause says the earlier Allow no longer applies. Allow
    then makes the run's file the allowed version; Drop restores the base's version; Pause run lets
    the person resolve it by hand, and the resolved file is checked like any other. An Allow covers
    the file's content at the answer, not its name: a later change to it differs from the allowed
    version and is held again, as a new concern;
  - that commit is pushed as it finishes, like any other, to the run's branch and, when the run has
    one, its draft pull request (ADR-013 §9). Neither is the person's code, so a change there is not
    kept. The draft's description names each held file still unanswered;
  - Land does not publish while any held file is unanswered, one held again counting afresh whatever
    its earlier Allow: it neither takes a draft out of draft nor opens a pull request ready for
    review, nor finishes one it adopts. So a held change reaches the person's code only through
    their Allow and their own merge, and the lock rests on the tool's refusal to publish, not on
    keeping the change off GitHub;
  - **Land checks the whole change once more,** on its arrival and before its pause: each locked
    file whose content at the branch's tip in the run's working copy differs from its allowed
    version is held, and asked in Land's pause, whichever commit changed it: an agent step's, a
    reader's edit committed apart, the tool's own, or a person's own commit in the run's working
    copy, which the person then answers, and whose change a Drop takes back. After a Drop in that
    pause the check runs again, with Land's Check and trial merge;
  - **a file GitHub acts on when pushed,** such as a CI workflow, is pushed like any other, held
    or not, so GitHub may run the agent's version, with the repository's secrets, before a person
    has read it. This repository, the tool's own, has no workflows, but `.github/` is not on its
    locked list, so a workflow a run writes would be pushed unheld and run. That was so before this
    addendum, and it stays open, as does the wider case: on any repository the tool runs on, a
    push of a run may also start that repository's existing workflows, those its triggers match,
    on the agent's code. A later addendum is to settle both. GitHub refuses a push that adds or
    changes a workflow file from a sign-in without its `workflow` permission; that does not stop
    existing workflows from running;
  - the run no longer stops directly after the step. Each held file becomes a concern in the next
    pause the tool adds at one of the judge's moments (§2): the end of the round it falls in, or
    for a step in no round the next moment, and at the latest the arrival at Land that publishes;
  - until then, later steps build on the held change, and the agents in them read it: a held rule
    document or `.claude/` setting is in force for the rest of the run until the person answers;
  - a file that several steps changed before the pause is one concern;
  - the answer gives each held file **Allow** or **Drop**. Allow keeps the file as the run has it
    now. Drop restores its allowed version, in the answer's own commit, pushed like any other, a
    file a Resolve left in conflict included: Drop writes the allowed version whole, so the base's
    change is kept there too, not lost with the agent's as ADR-010's addendum had it. The later
    steps that built on the change lose that part of their footing. A Check before Land always
    tests the code without it; when no review follows the Drop, the pull
    request names the dropped files under "Changed after the last review" (ADR-013 §10), as it
    names a reader's edit. For a dropped rule document or setting, it also names the steps that ran
    while the agent's version was in place.
- **The tool, not the judge, holds the files and puts the concerns in the pause.** The judge is
  handed the held files with the record, so it may flag them in its own questions, and adds those
  questions to the tool's concerns. A run without a judge, or one whose judge failed (§6), still
  pauses at those moments for every other concern, held files included. The stop on a locked file
  never rests on an agent.
- **After each answer, the judge reads it** (a moment added to §2), when the pause carried a
  reviewer's or the judge's question. It presses `still_open` for each question the answer left
  unanswered, naming its ID and what is missing; a question it does not press is answered. In that
  session it asks nothing new: a new question waits for its next moment. The tool checks the rest
  itself: a held file is answered only by its own Allow or Drop, and a loop's own reason by the
  choice. In a run with no judge, the answer answers every question. *(Narrowed 2026-10-14 by
  ADR-013's addendum of that date on posting reviews: at the arrival at Land that publishes, this
  session also writes the paragraph posted with the run's reviews.)* *(Narrowed 2026-10-23 by #444,
  pull request #582: only an answer of Continue with feedback is read. Continue without resolution
  ends the asking, and Pause run takes nothing from the answer, so neither is read.)*
- **When anything is still open, the run pauses again** at once, between the same two steps: the
  tool adds a new decision directly after the answered one, carrying only what is open and what the
  judge said is missing. A held file the answer gave neither Allow nor Drop is still open. Each
  answer is one event on its own decision, recorded in one write, as at any decision (ADR-009).
  *(Changed 2026-10-23 by #444, pull request #582: the answer is still recorded in one write, but
  asking again what the judge pressed is a second write after it. A reading takes minutes, so it
  runs after the answer's write, outside the person's request, and before the next step starts. A
  held file is still asked again in the answer's own write; when the reading then leaves questions
  open, they join that same pause.)*
  Answered concerns are not asked again. This repeats with no limit (the
  owner, 2026-10-14). Asking until answered is not "asking the same again without something new"
  (§5).
- **What the three choices do here:**
  - **Continue with feedback,** the first time a pause is asked, does for each reason what ADR-013
    §8 says. Asked again, the loop's own reason is already answered, so it only hands the words on:
    it adds no round and does not start a loop's count again.
  - **Continue without resolution** ends the asking: each question still open is listed in the pull
    request as left open, under "Raised by the conflict judge" for the judge's, under "Continued
    with open findings" for a reviewer's, and under ADR-013 §10's headings for a loop's own reason.
    The first time a pause is asked it also ends the loop as ADR-013 §8 says; asked again, it ends
    no loop. It is refused while a held file has neither Allow nor Drop, with a message naming the
    file, since a held file is never published unanswered. Continue with feedback is not refused:
    the file is asked again.
  - **Pause run** rests the run, as at any decision, and takes nothing else from the answer: Resume
    brings the same pause back as it stood.
  - **A pause that carries only held files** goes on with either Continue, under the same rules: a
    file left unanswered is asked again, and Continue without resolution is refused until each has
    its answer. Neither ends a loop or starts a loop's count again: every loop's count passes over
    held files, as ADR-010's addendum has it.
- **A Drop in the last pause, at the arrival at Land that publishes,** has nothing after it. Land's
  Check and trial merge run again first, as at any arrival at Land, and the pull request names the
  dropped files under "Changed after the last review" (ADR-013 §10).
- **A judge that fails while reading an answer,** or whose session a tool stop cuts off (§6 does not
  run it again), counts every question as answered, as §6 never lets a judge hold up a run, and the
  pull request says the answer was not read. Held files are still the tool's to check.
- **A run that fails or is cancelled with a file held** pauses for nothing (§2). Its held change
  stays on the run's branch, unpublished, and its draft is closed as for any such run (ADR-011). A
  retry puts back only the failed step's own files (ADR-010's addendum); a file an earlier step
  held stays held, and the Retry carries it, unanswered, to the next moment. A run that never
  publishes never publishes it.
- **The pull request lists every pause:** each concern, each answer, and each time a concern was
  asked again.
- **What this settles in ADR-010's addendum on locked files:** whether the judge runs before or
  after a locked-files decision. There is no separate decision any more.
- **What it costs:** one more judge session after each answer that carried a question (cost is
  parked, so it is only recorded); later steps, and the agents in them, working on a change the
  person may drop, rule documents and settings included; and a change not yet allowed visible on
  the run's branch and draft pull request until the answer.
- **Built today, and what waits:** a step whose commit held locked files is pushed like any other
  and publishing waits for the answer (#443). The run no longer stops directly after it: each held
  file is asked in the joined pause (#433) at the judge's moments, with or without a judge, and at
  the latest on arriving at Land (#556). Asking a reviewer's or the judge's question again waits
  for #444. *(Built 2026-10-23 by #444, pull request #582: the judge reads each answer of Continue
  with feedback to a pause with questions, and the run asks again what is open.)*

### Settled while writing this addendum

- **The tool holds the files and puts every concern in the pause,** and the judge flags held files
  only in its own questions, so the lock never rests on an agent. The owner said the judge "should
  flag" locked files; the deterministic hold is kept from ADR-010's addendum.
- **The next moment for a held step in no round,** with the arrival at Land as the latest.
- **The `still_open` press,** and that the session reading an answer asks nothing new.
  *(Narrowed 2026-10-14 by ADR-013's addendum of that date on posting reviews: at Land it also
  writes the paragraph.)*
- **A pause asked again is a new decision,** each answer one event.
- **`stand-off` from the first round,** not after two.
- **A file held by several steps is one concern,** a file Allowed and changed again is held again,
  and what Allow and Drop keep or put back, a base merge's change included.
- **The list the checks read:** the run's base's list with the Allowed changes, never a held one;
  and **a locked file's allowed version,** the one thing every check compares with and Drop
  restores, with an Allow covering the file's content at the answer.
- **Land's check of the whole change,** on its arrival and before its pause, whoever made the
  change; and the draft's description naming unanswered files.
- **A dropped rule document names the steps that ran under it.**
- **A reviewer's question left open goes under "Continued with open findings".**
- **The three choices on a pause asked again, and on one that holds only files;** Pause run takes
  nothing else from the answer.
- **Continue without resolution is refused** while a held file is unanswered.
- **A dropped file no review saw after it is named,** and a Drop at the last pause runs Land's
  Check and trial merge again.
- **A failed or cut-off reading** counts as answered, and is said so in the pull request.
- **What publishing means for the gate:** Land does not take a draft out of draft, open a pull
  request ready for review, or finish one it adopts while a held file is unanswered. The owner chose
  a gate at merging; publishing is where this tool has one, as the owner merges.
- **A held change through a failure, a cancel and a Retry.**
- **The pull request lists every asking.**

## Addendum, 2026-10-25 — a card from outside the repository is one more concern in a pause

Decided by the owner on 2026-10-24, in answer to the review of card #628, which asked that a card
written by someone outside the repository ask the person before a run reads it, where it had been
refused at the start (`STEP_MOVES_SPEC.md`, B9). The owner chose that the pause stores the exact
text it asked about, so the person's Allow can never cover text they did not read, and that this
addendum is hand-written in the card's pull request, as for #570 and #576. It adds one kind of
concern to the addendum of 2026-10-14, "one pause, every concern", and changes nothing else in it.

- **What a card from outside is.** A card whose writer GitHub does not report as trusted on the
  repository, a deleted account included. Its text is the writer's, not the person's, and every
  agent a run starts reads it as its task. Before this addendum a run on such a card stopped at the start with
  a refusal; now it asks.
- **The pause comes before the first agent step,** as its own pause with one concern, of the kind
  `outside card`, and the run goes no further until the person answers. It is a pause of its own
  and never joins another: the first time it is asked nothing else falls there, and a repeat asking
  (below) may sit beside another pause. The concern names the writer's login, or says the account
  no longer exists. It is the tool's, found in deterministic code on every pass over the card, and
  never an agent's or the judge's: like a held file, the lock does not rest on an agent.
- **What the answer covers: this text and no other.** The concern stores the card's title and
  body exactly as the tool asked, kept whole in the step list, together with the card's version, a
  SHA-256 of that same text, the text the agents are handed. The popup shows the stored text, as
  plain text and never as rendered markdown, so a writer cannot show the person one thing while
  the run reads another. If the live card now differs from it, the popup says so in one sentence.
  Allow means "run this version", and Drop means "do not run this card". Any difference counts as a
  change, a trailing space included; nothing is tidied before the comparison.
- **Every pass checks it again.** At the start of each pass over the run, the tool rebuilds the
  card, computes its version and compares it with the newest answered outside-card concern, by its
  position in the list; the steps of that pass all use that one copy. A card edited after an Allow,
  or between the question and the Allow, is asked again under the same concern ID with the new
  text, before the step the pass is about to take. A card put back to a version the person allowed
  runs, since only allowed text is run, unless a later answer, such as a Drop given to the edited
  text, is now the newest. An agent, and the conflict judge's own brief and its copy of
  the card, are handed the card's text only while the newest Allow matches its version; otherwise
  the card is withheld from them.
- **The choices.** Allow or Drop travels beside the choice, as a held file's does. Continue with
  feedback with neither asks again; Continue without resolution is refused until the card has one
  of them, since a card from outside is never run unanswered; Pause run takes nothing from the
  answer, and Resume brings the same pause back. Drop ends the run with a sentence saying so, as
  a refusal did. When the first asking is dropped, no draft pull request has been opened: the
  draft opens only after the person's Allow, so the point at which it opens leaves this pause out.
  A Drop at a repeat asking, after an edit, may end a run whose draft is already open, which is
  closed as for any run that ends (ADR-011).
- **A step already running cannot have a pause put before it.** A Retry of a step already under
  way, when the card is not allowed as it reads now, stops with a sentence telling the person to
  run the card again, which is when they are asked. A Retry of a card still allowed as it reads
  goes on.
- **Stored with the run, no migration.** The concern, its version and its text are fields of the
  step list's JSON, optional on read. A run stored before this addendum holds no such concern and
  shows no text block, and a Retry of one stops as above.
- **What it costs, honestly.** The full text of the card is stored at each asking. The writer's
  login appears in the pull request's words and in the run record the judge's working folder
  receives. The card's body does not, but its title does: the title kept when the run started,
  which is not the approved one, becomes the pull request's title and the record's "Card" row, and
  the judge's brief falls back to it when the card cannot be read. Two reads still use the live card's text to decide
  which locked files it names, never to hand it to an agent: the draft pull request's description,
  and the judge's list of held files. A writer could edit the card to name a locked file and change
  what those say is held; Land's own check reads the approved text. Closing this is left to a later
  card, as card #628 puts the draft's read outside its scope.
- **Built today.** Card #628, pull request #666.

## Addendum, 2026-12-09 — the judge is handed no cost (#859)

Decided by the owner on 2026-12-09, with epic #438 reshaped to cost reporting only (ADR-013's addendum of the same date).

A judge session's cost is recorded on its `JudgeSessions` row and shown on the page apart from the steps' cost, and is added to nothing: #411's total covers the steps only.

The criteria table loses `no-cost-figure`, and `slow-progress` loses its cost clause. The judge's numbers are the four the tool keeps: `roundsSinceLastDecision`, `openFindings`, `lowestOpenFindings` and `returnsToTheTests`.

The session file loses the two cost numbers, `runCostSoFar` and `stepsWithoutCost`. Its `formatVersion` stays 1: they were always null, and nothing reads the reports back.
