# ADR-014 — A conflict judge watches each run, records what goes wrong, and may ask a person

The idea and its rules are the owner's, given on 2026-10-13 in answer to an audit of ADR-013 that
found more edge cases than a record can settle by reasoning (quoted under "The owner's decision").
The rest was settled by the writer the same day, so the cards can be written; it is listed under
"Settled while writing this record", and the owner may change any of it by an addendum. Status:
**accepted once its pull request merges. Not built; its cards are filed after it merges.**

## In short

- **An agent that is not one of the run's steps** reads the run's record at fixed moments and judges
  it against a list of situations that go wrong.
- **What it sees is written into one folder on the machine,** one file per session with fixed
  fields, so how often each situation happens can be counted, by level, model and repository,
  rather than argued.
- **It may ask the person,** by pausing the run between two steps with an ordinary decision. Every
  question it asked, and the answer, is written into the run's pull request.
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

  Nothing is read from its prose.
- **Its cost counts** toward the run's total and its cost ceiling (ADR-013 §7), and is shown apart
  from the steps' cost. The ceiling never holds back a judge session. *(The cost ceiling is parked,
  2026-10-13: ADR-013's addendum of that date on the cost ceiling.)*

### 2. When it runs

- **After every loop round,** once the tool has worked out what follows the round, and before
  anything follows it, a decision the round added included. That is where a stuck loop shows.
- **Once before Land publishes,** at the arrival at Land that publishes (its trial merge clean, or
  the person continued without resolution), over the whole run.
- **When a run succeeds, and each time it fails,** to record only: nothing is left to pause. Not
  after a Cancel or a Discard, which ask for nothing more to be spent.
- **It runs between two steps, while nothing else runs.** So a person is still asked between two
  steps, never inside one (ADR-008 §5), the tool's one write per decision holds, and no two agents
  run at once except a round's two reviewers (ADR-013 §5).

### 3. What it judges: criteria, fixed in code

- **A criterion is a row fixed in code,** like a level (ADR-013 §3): an ID, one sentence of what to
  look for, and where in the record it shows. A row is added by a card, from what the reports show.
- **It records what a loop already pauses on too,** so the folder holds the whole spread, not only
  what the measures miss.
- **The judge is handed the tool's own numbers** (the loop's count and low, its rounds without
  progress, the run's cost, the steps that reported no cost) and reads facts the tool can check
  from the record, rather than guessing them.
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
- **Files are only added,** never edited or removed by the tool.
- **The folder stays on the machine** (ADR-012): it is not in any repository and not shared.
  Reports quote the record, which may quote code.
- **Counting comes first as plain files:** a script can count them by criterion, level, model and
  repository. A page that shows the spread is later (Not now).

### 5. When it asks

- **It may ask about any situation it names,** which is the owner's "right to escalate to a human".
  It is told to ask when it judges that the run would otherwise spend effort that cannot lead
  anywhere, or has done something the rules forbid, and is handed its earlier questions in this run
  and their answers, so it does not ask the same again without something new.
- **The question is a pause outside a loop** (ADR-013 §8): an ordinary decision with the three
  choices, sitting before the next step and carrying no loop. When the round already added a decision
  of its own, or the cost ceiling would hold back the next step, the question rides in that one
  decision, and the person answers once (ADR-013 §8). *(Narrowed 2026-10-13 by ADR-010's addendum
  on locked files: the question never rides in a locked-files decision, which comes first and
  alone.)*
  - **Continue with feedback** goes on; the words reach later agent steps, and the count of the loop
    it sits in starts again (ADR-013 §6).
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
  session.
- **A Retry of the run does not repeat judge sessions that already ran.** When the tool stops while
  the judge runs, that session is dropped, not run again; the next moment runs the judge as usual.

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
   Rows that need the findings ledger wait for #213.
2. **The judge asks:** `ask_person`, its decision, and the pull request's section.
3. **The ledger's rows,** after #213.

The first card comes early in milestone 2, so the counts exist before the rules they test are
built.

## Settled while writing this record

The owner decided the judge, its folder, counting rather than arguing, the audit's edge cases as its
criteria, its right to escalate, and the escalation in the pull request. The writer settled:

- **Its own pick in Settings,** stored on the run when it starts, a cheap model by default (§1).
- **The ceiling never holds back a judge session,** though its cost counts (§1).
- **The tool checks the working copy after a judge session,** and treats a change as a reader's
  (§1).
- **It is not a step** (§1).
- **Its three presses,** `done` included, and its isolation (§1).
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
