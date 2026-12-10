# ADR-011 — A run's lasting record is its pull request on GitHub

Decided 2026-10-07 by the owner, in a design conversation about where a run's history should live
once its card is done, and revised the same day with the owner's answers to the first draft.
Status: **accepted: §1, §2, §6, and §3's rule that the trimming is the tool's own code.
Proposed: §4 and §5. Open: the trimming rules and GitHub's keeping of pull refs, with the rest
listed at the bottom.** The cards are named under *What it changes in the cards*.

This record **narrows**:

- `VISION.md`, *One computer, one person, one running copy of the tool*: the tool is now internal
  and its finished runs are read from more than one computer. Each run still has one writer, the
  computer that ran it; any other computer only reads; *(Narrowed 2026-10-09 by ADR-012 §1: the
  tool is for a team and for others who set it up themselves, each running their own copy; marked 2026-10-13.)*
- `ADR-001-step-commits.md` and `ADR-002-remembering-runs.md`, which say a run's history lives in
  its branch: the branch is deleted when its pull request merges, and the history then lives in
  the pull ref (§2);
- `ADR-002-remembering-runs.md`: the runs database stays, but as the working memory of a run whose
  pull request has not merged or closed, not as its history. It **closes** ADR-002's open
  question, *whether a stored run is ever deleted*: yes, as soon as its pull request merges, or is
  closed on a run that finished (§1);
- `ADR-003-steps-pushed-and-runs-resumed.md`, corrected 2026-09-17, which left *where a run's
  record should live* to be decided.

It **amends** `ADR-005-what-a-run-holds-and-when-it-lets-go.md`: *the row stays* no longer holds
for a run whose pull request has merged or closed, whoever did it and wherever. The addendum of
2026-09-19 already let the merge button delete the row; this extends that to every merge, and
treats a close the same way.

It **keeps**:

- every step pushed, and nothing ever reset or force-pushed by the tool (ADR-003). The lasting
  record depends on it;
- a step's words in files sealed by its commit, cleared from the branch at landing (ADR-007 §7);
- the agent edits files and nothing else (`CLAUDE.md`, Rules): it does not write the record, and
  no model condenses it (§3).

## The problem

- **A merged run's history is on no computer.** A done card draws its steps from the run's row in
  the runs database. The merge button deletes that row (ADR-005, addendum), so after a merge even
  the computer that ran it has no steps to draw, and no other computer ever had them (#302).
- **Nothing says where the record is once the pull request merges.** Checked on 2026-10-07 against
  this repository's settings and the code:

  | Where | What is left once the pull request merges |
  | --- | --- |
  | the commit on `main` | the pull request's title and number, and any `Co-authored-by` lines GitHub gathers from the commits. Nothing about the run: the repository allows only squash, its squash message setting is *blank*, and `PullRequestClient.MergeAsync` passes no body |
  | the run's branch | deleted by the repository setting |
  | the *pull ref*, `refs/pull/<n>/head` | every commit the branch ever had: each step, each attempt, their trailers, and the words files in their history. GitHub makes one for every pull request and keeps it after the branch is deleted; `git fetch origin pull/<n>/head` brings it back |
  | the pull request's description | the readable account `PullRequestWords.Body` wrote |
  | the run's row | deleted by the merge button; kept, until #90 is rebuilt, when the merge happened elsewhere |

- **The description points at a branch that is gone.** Its "Reading it back" section tells a
  person to run `git log` on the run's branch, which is deleted when the pull request merges.

## What GitHub keeps, and for how long

- **GitHub has kept every pull ref so far, merged or closed.** On 2026-10-07 this repository had
  163 of them, one for every pull request back to #1 (August 2025), and only two branches.
  GitHub's own documentation calls these refs *temporary*, and states no expiry and no guarantee.
  The one removal it describes is GitHub Support's, when sensitive data is purged. The ref goes
  with the repository, since a transfer keeps the pull requests, and is not copied to a fork.
  (`refs/pull/<n>/merge` is a different ref, and nothing here depends on it.)
- **The description is kept with the pull request, but it is not sealed.** Anyone with write
  access can edit it, and an edit can change or break anything inside it. A hidden comment is
  hidden only on the page; the editor shows it. GitHub rejects a description over 65,536
  characters; its documentation does not say so, but its error does. #241's is 8,846, about a
  seventh of the cap.
- **A commit on `main` is permanent and nobody edits it**, but it holds only what the merge puts in
  it.
- **Size in git is small.** In #307's pull request (nine steps, three review rounds) the record
  files add up to 51 KB over all its commits, against about 5 MB for every version of every file in
  it, before git compresses anything. The character cap on the description is the limit that bites
  first, not the repository's size.

## The decision

### 1. GitHub is the lasting record; the runs database is working memory

- **A run's row goes as soon as its pull request merges, however it merged.** The merge button
  deletes it at once, as today. A merge made anywhere else is seen when the tool next reads GitHub:
  at startup, and on the board's poll of GitHub, every 30 seconds while the board page is open
  (#90). The run is then disposed of as the merge button disposes of it: working copy, transcript,
  row, moves and costs. The tool does not report the merged moment or move the card; GitHub moves
  it. A run still working or waiting is let go once it comes to rest, since Discard refuses it
  until then. Only the computer that ran a run ever holds its row, so that is the only one that
  deletes anything.
- **A pull request a person closes, on a run that finished, is treated as if the tool had closed
  it**, by Discard (#89): the branch is deleted, the card goes back to the column it started from,
  and the row goes. If the person reopens it on GitHub, there is no run left to resume; they run
  the card again.
- **A closed pull request on a failed, interrupted or cancelled run lets nothing go.** The tool
  closes such a run's draft itself (`RunCoordinator.CloseDraftAsync`), and Retry reopens it, so a
  closed pull request there cannot tell a person's close from the tool's. Those runs are kept for
  Retry, and #91 releases their working copy after a set number of days. A merged one is let go
  like any other.
- **The tool does not compare tips first.** This is Discard's path, which has never checked. A
  commit whose push failed was never in the pull request, so it is not part of what merged.
- **Nothing is kept back for a run merged before #302** (accepted by the owner, 2026-10-07). Its
  description has no run block, so its done card draws the card stop alone. Its steps and words
  are in its pull ref (§2). What is lost is what only the row held: its moves, and its time and
  cost. The same goes for the cost of any run from before the cost trailers (§6).
- **Until the row goes, the computer that ran it reads the row**, which also has the moves. Once
  it is gone, every computer reads the run from GitHub.
- **A run with no pull request stays on the computer that ran it, for now** (#302, owner
  2026-10-06). It leaves when it is discarded, or when the card is run again (#289). Its working
  copy is released after a set number of days (#91), whether it failed, was interrupted, was
  cancelled, or finished without changing anything.
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: a run's draft opens after its first
  pushed step, so only a run that stops before its first push has no pull request.)*
- **GitHub only, for now.** The tool is internal. Git-based hosts come next (GitLab and Azure
  DevOps, with #131), and the pull ref does not carry over to them unchanged (Still open). Jira is
  later and needs its own answer, because it holds no commits. *(Narrowed 2026-10-09 by ADR-012 §1
  and §2: the tool is each person's own copy, not an internal one, and another forge is built only as
  a connector, when somebody using the tool needs it; marked 2026-10-13.)*

### 2. The record lives in the run's own git history, not beside it

- **No records branch.** A branch kept only for records was considered and ruled out: people
  expect a run to live where their work lives, and a branch they never asked for reads as clutter.
- **The full record is the pull ref.** It holds every step's commit with its trailers, every
  attempt, and the words files in their history. The tool never rewrites it, and a reader fetches
  `pull/<n>/head`, never the branch. No card reads it yet; today it is there for people.
- **The board reads the description's run block** (#302): a small, versioned summary in an HTML
  comment GitHub does not display, with every step's name, who did it, its state, round and
  sentence, the review's verdict and the assumptions. No time and no cost (owner 2026-10-06): they
  travel in the step commits instead (§6). The tool is the only writer of the block; a person's
  edit to it is treated as damage, and nothing may rely on the block being there.
- **When a card has more than one pull request** (a run replaced under #289 leaves a closed one),
  the done card reads the merged one.
- **The run record page** (`.kncode/runs/<id>.md`) is already a trimmed account of the run in git.
  It is in the pull ref, cleared from the branch at landing, and nothing reads it back
  (`RunRecordFile`). It gains the cost table in §6 and is rendered from the one record in §3.

The owner asked for trimmed run data to go to GitHub *as commits*. The step commits carry it, with
their trailers, their words files and, from §6, their cost; the block in the description is what
the board reads; §5 would add a pointer on `main`.

### 3. What goes up is trimmed before it is pushed

Only what a reader needs leaves the computer. The live transcript is never stored: it is in memory
only. Every move stays in the runs database (`StepMoves`) and is deleted with the row, for good.
What each agent step spent goes up in its commit (§6).

**The trimming is deterministic: the tool's own code, never a model** (owner 2026-10-07). One
builder in the tool turns a run into its record from the fields the run already holds. The block,
the run record page and anything written into the squash commit (§5) are renderings of that one
record, so they cannot disagree. A model's summary would read differently every time it ran, and
would make the record depend on a model being available when the pull request is written. Which
fields it keeps and what budgets it cuts to are not decided (Still open); the builder's card
proposes them.

What it costs: a cut made by rule can drop an event a person would have called important. The
answer is to change the rule. The builder is code that is expected to change often, as the tool
learns what matters, and a change to it is an ordinary card. A new rule applies to runs from then
on; what is already pushed is not rewritten.

### 4. Every attempt is kept, so the record grows with retries

**Checked on 2026-10-07: a retry never force-pushes.** The only pushes are a plain `git push
--set-upstream origin <branch>`, in `StepCommits` and `LandingStep`. Nothing in the backend runs
`git reset`, a rebase, an amend or a force-push on a run's branch. The only ref the tool deletes is
a run's own branch, when a run that never merged is discarded. A retry first commits whatever the
ended attempt left behind, with its outcome, attempt and cause
(`RunCoordinator.CommitLeftBehindAsync`). It then puts the step's starting files back with
`read-tree`, commits them as `Retry <step> <card> — attempt <n>` (`RunCoordinator.GoBackAsync`;
#74 called it the Resume commit), and pushes.

So every attempt is in the pull ref, each with its commit, trailers and words file. Nothing an
attempt did is lost, and that is what ADR-003 wanted. The cost is that a card retried many times
carries every try.

**Proposed:** the block says how many attempts a step took, in an `attempts` field left out when
there was one. This is not #302's `round`, which counts the review loop's rounds. Adding a field
keeps the block at version 1 (#302).

### 5. Proposed: the squash commit on `main` points back at the run

When the tool merges, it passes the commit's body to `gh pr merge` with `--body`, ending in two
trailers: `Run-Id` and `Card`. Then `main` itself says which run made each change, a person can
find the pull ref from `git log` alone, and the repository's blank-message setting no longer
decides what `main` remembers. A merge done on GitHub's own page carries no trailers, and the pull
request number in the title is still enough to find the pull ref.

**Not yet tested.** GitHub adds its own `Co-authored-by` lines to a squash commit, after a blank
line. If it adds them after the tool's body too, git reads only that last paragraph as trailers,
and `Run-Id` and `Card` are found by searching the message, not by git's trailer reading. Try it on
a scratch repository before building this.

### 6. What each agent step spent travels in its own commit

Decided by the owner on 2026-10-07: cost is worth keeping, and it goes into the commits rather than
into a home of its own. The trailer names and the choice of figures below (time, turns and tokens
as well as dollars) are this record's reading of "cost data", for the owner to confirm on the card.

- **Each agent step's commit carries what that attempt spent, as trailers**: `Cost-Usd`,
  `Duration`, `Turns`, `Input-Tokens`, `Output-Tokens`, `Cache-Read-Tokens`, `Cache-Write-Tokens`
  and `Reasoning-Tokens`. A figure the agent did not report is left out, never written as zero.
  `Cost-Usd` is what the attempt would have cost at pay-as-you-go prices, as `StepCosts` holds it.
- **It is known in time.** `AgentStepRunner` has what the agent spent before it writes the step's
  commit. An attempt that succeeded, failed, timed out or ran out of allowance carries it. A
  cancelled attempt's commit carries none: the agent was killed, reported nothing, and the tool
  does not estimate. An agent that could not start spent nothing. An attempt cut off by the tool
  stopping writes no commit of its own, so its spending is not recorded.
- **Always written.** `StepCosts` rows are written only when diagnostics are on; the trailers are
  written on every run.
  *(Changed 2026-12-09 by the owner, #859: epic #438's card #411 takes the `StepCosts` rows out from
  under the diagnostics switch, so they too are now always written.)*
- **The run record page shows it.** `.kncode/runs/<id>.md` gains a table of what each step spent,
  read from the earlier commits' trailers and, for the step being committed, from the figures about
  to be written to its own. The page is rebuilt before every step's commit, so its last version
  before landing clears it is the whole run's account, cost included, in the pull ref.
- **Not in the description.** #302's block still carries no time and no cost.
- **Queryable with git alone:** `git log --format='%(trailers:key=Cost-Usd,valueonly)'` over a
  pull ref, which is how cost across merged runs is read once their rows are gone.

## What it costs, honestly

- **The description is the weakest of the three places** (the description, the pull ref, `main`).
  A person can edit the block away. The reader then draws the card stop alone (#302), and the pull
  ref still holds everything.
- **GitHub's keeping of pull refs is a behaviour, not a promise.** If that changes, the full record
  goes with it, and with it the cost, which only the pull ref carries. Only the description and
  `main` are left.
- **The database's cost queries see only runs that have not merged or closed.** Deleting a row
  deletes its `StepCosts` and `StepMoves`, so the queries in `RUN_STORE_DESIGN.md` §14 cover the
  runs still on this computer. Cost across merged runs is read from the pull refs' trailers (§6).
- **Anyone who can read the repository can read what a run cost** (accepted by the owner,
  2026-10-07). Fine for this internal, private repository; it would matter if the tool were run
  against a public one. *(Narrowed 2026-10-09 by ADR-012 §1: other people now run the tool against
  repositories of their own, so "internal, private" describes this repository only; marked 2026-10-13.)*
- **The run board loses merged and closed runs.** It lists what the runs database holds, so after
  §1 it shows only runs whose pull request has not merged or closed. A merged run is read from its
  done card (#302) and its pull request. No card builds a history list from GitHub.
- **A closed run leaves no done card behind.** Its card goes back to its start column, so nothing
  on the board draws it. Its history is in the pull ref alone.
  *(Narrowed 2026-10-30 by #745, the owner's decision: Discard leaves one line on the card. When the
  tool discards a run it writes one comment on the card's issue saying a run was discarded, how it
  ended and what its last step said. If the run had a pull request, the line names it and says its
  commits are kept at `pull/<n>/head`. If the run never opened one, the line says so and is all that
  is kept of the run. A merge, and a discard that leaves what the run published alone, write no
  line. The record itself is still the pull ref alone: the board draws none of it, which waits for
  #314 and #592. This also narrows ADR-003's addendum of 2026-09-15, where Discard "keeps meaning
  'forget this run entirely'".)*
- **A failed run whose draft a person closed stays** until it is retried, discarded, replaced
  (#289) or its working copy expires (#91), because the tool cannot tell that close from its own.
- **A failed run is not seen from another computer**, until something carries a run that never
  opened a pull request.
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: another computer draws a failed or
  cancelled run while its branch exists. One that stops before its first push is still never seen.)*
- **People also commit to a run's branch.** #307's pull ref has nine commits pushed by hand after
  the run, one of them a merge of `main`. A `Run-Id` trailer is not enough to tell a step: the
  landing's cleanup commit, a retry's commit and a left-behind commit carry one too. A reader takes
  a commit as a step's ending only when it has `Step`, `Step-Id` and `Outcome`, and reads the
  `Attempt` trailer to tell a left-behind commit from the attempt that followed it. `Step-Position`
  stays as where the step stood when the commit was made, but nothing finds a step by it (#374).
  *(Changed 2026-10-12 by #382, in place and without a mark: a reader needed `Step`, `Step-Position`
  and `Outcome`. Marked 2026-10-13.)*

## What it changes in the cards

- **Order: the cost trailers (§6) and #302 first, then #90.** A run whose row goes before them
  loses its cost and its board drawing. The record builder needs the first two but not #90, and
  runs before or after it. #91 runs after #90.
  *(Changed 2026-12-08 by the owner, with #90 and #313: the cost trailers no longer go before #90.
  #313 is parked with the cost epic, #438, and #90 runs without it, so a run let go before the
  trailers exist loses its cost. Its board drawing is safe already, through #302's block. #91 still
  runs after #90.)*
  *(Changed 2026-12-09 by the owner, #859: #313 is no longer parked. Epic #438 is cost reporting only
  and #313 is its lasting record, first in its order. A run merged before it landed lost its
  cost.)*
- **The cost trailers (§6)** — a new card, #313: the trailers only.
- **#302** builds the block in §2. Its line that time and cost "stay on the computer that ran it"
  now reads that they travel in the step commits (§6). The block has no character budget until the
  builder sets one. It carries the attempts count in §4 if that is agreed before #302 runs;
  otherwise the count is a change to the builder.
- **The record builder (§3)** — a new card, #314. The block, the run record page and the
  description's "Reading it back" section, which then points at `pull/<n>/head` instead of the
  deleted branch, all render from one trimmed record, and the run record page gains its cost table,
  read from the trailers.
- **#90** — rewritten: a merged pull request, or a finished run's closed one, lets its run go
  entirely, row included, at startup and on the board's poll of GitHub.
  *(Narrowed 2026-12-08 by #90's card, the owner's choice: the board's poll starts the pass at most
  once every five minutes, and the pass asks GitHub once per repository for all its runs, not once
  per run.)*
- **#91** — it relied on helpers #90 no longer adds, so it now adds them itself. It also releases
  the working copy of a run that finished without a pull request, which #90 used to do, and of an
  interrupted run. Such runs keep their row.
- **Epic #67**: its open question, *whether a stored run is ever deleted*, is closed by §1.

## Still open

- **The trimming rules in full**: which fields, and which word and character budgets. The record
  builder's card starts from a proposal; the owner settles it there.
- **Whether the owner accepts GitHub's unpromised keeping of pull refs**, or wants a second copy
  somewhere for the runs that matter.
- **The attempts count** (§4).
- **The squash trailers** (§5), after a scratch-repository test.
- **What the block shows for a step that ran twice.** The sentence is the step's `Detail`, which
  the row holds for the last attempt only. The earlier attempt's words stay in the pull ref.
- **Other hosts.** GitLab documents that a merge request's `refs/merge-requests/<iid>/head` is
  deleted 14 days after the merge request closes or merges, so §2's full record, §6's cost
  included, would not survive there as it stands. Azure DevOps documents nothing about how long it
  keeps a pull request's refs or commits. Decided with #131.
