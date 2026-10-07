# ADR-011 — A run's lasting record is its pull request on GitHub

Decided 2026-10-07 by the owner, in a design conversation about where a run's history should live
once its card is done. Status: **accepted for §1, §2 and for trimming what goes up (§3).
Proposed, and waiting for the owner: what does the trimming (§3), how attempts are counted (§4)
and the squash trailers (§5). The open parts are at the bottom.** The first card is #302.

This record **narrows**:

- `VISION.md`, *One computer, one person, one running copy of the tool*: the tool is now internal
  and its finished runs are read from more than one computer. Each run still has one writer, the
  computer that ran it; any other computer only reads;
- `ADR-001-step-commits.md` and `ADR-002-remembering-runs.md`, which say a run's history lives in
  its branch: the branch is deleted when its pull request merges, and the history then lives in
  the pull ref (§2);
- `ADR-002-remembering-runs.md`: the runs database stays, but as the working memory of a run whose
  pull request has not merged, not as its history. It **closes** ADR-002's open question, *whether
  a stored run is ever deleted*: yes, once its pull request has merged and GitHub has the run (§1);
- `ADR-003-steps-pushed-and-runs-resumed.md`, corrected 2026-09-17, which left *where a run's
  record should live* to be decided.

It **amends** `ADR-005-what-a-run-holds-and-when-it-lets-go.md`: *the row stays* no longer holds
for a run whose pull request has merged, whoever merged it and wherever. The addendum of 2026-09-19
already let the merge button delete the row; this extends that to every merge.

It **keeps**:

- every step pushed, and nothing ever reset or force-pushed by the tool (ADR-003). The lasting
  record depends on it;
- a step's words in files sealed by its commit, cleared from the branch at landing (ADR-007 §7);
- the agent edits files and nothing else (`CLAUDE.md`, Rules): it does not write the record.
  Whether the tool may ask a model to condense it is not decided (§3).

## The problem

- **A merged run's history is on no computer.** A done card draws its steps from the run's row in
  the runs database. The merge button deletes that row (ADR-005, addendum), so after a merge even
  the computer that ran it has no steps to draw, and no other computer ever had them (#302).
- **Nothing says where the record is once the pull request merges.** Checked on 2026-10-07 against
  this repository's settings and the code:

  | Where | What is left once the pull request merges |
  | --- | --- |
  | the commit on `main` | the pull request's title and number, and any `Co-authored-by` lines GitHub gathers from the commits. Nothing about the run: the repository allows only squash, its squash message setting is *blank*, and `PullRequestClient.MergeAsync` passes no body |
  | the run's branch | deleted by the repository setting, and, once #90 is built, by the tool where the setting is off |
  | the *pull ref*, `refs/pull/<n>/head` | every commit the branch ever had: each step, each attempt, their trailers, and the words files in their history. GitHub makes one for every pull request and keeps it after the branch is deleted; `git fetch origin pull/<n>/head` brings it back |
  | the pull request's description | the readable account `PullRequestWords.Body` wrote |
  | the run's row | deleted by the merge button; kept, under ADR-005, when the merge happened elsewhere |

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

- **A run's row goes once its pull request has merged, however it merged, and only once GitHub has
  the run.** The merge button deletes it at once, as today. For a merge made anywhere else, the
  tool deletes it the next time it looks: at startup and when the run board opens (#90). It first
  checks that the description holds a run block it can read (#302) and that GitHub has the run's
  last commit. If either is missing, the row stays. It releases the working copy first and deletes
  the row last, because the row is the only handle on the folder.
- **Rows of runs merged before #302 stay,** because their descriptions have no block and the row
  is the only copy of their steps.
- **Until the row goes, the computer that ran it reads the row**, which also has time, cost and
  moves. Once it is gone, every computer reads the run from GitHub.
- **A run with no pull request stays on the computer that ran it, for now** (#302, owner
  2026-10-06). It leaves when it is discarded, or when the card is run again (#289).
- **GitHub only, for now.** The tool is internal. Git-based hosts come next (GitLab and Azure
  DevOps, with #131), and the pull ref does not carry over to them unchanged (Still open). Jira is
  later and needs its own answer, because it holds no commits.

### 2. The record lives in the run's own git history, not beside it

- **No records branch.** A branch kept only for records was considered and ruled out: people
  expect a run to live where their work lives, and a branch they never asked for reads as clutter.
- **The full record is the pull ref.** It holds every step's commit with its trailers, every
  attempt, and the words files in their history. The tool never rewrites it, and a reader fetches
  `pull/<n>/head`, never the branch. No card reads it yet; today it is there for people.
- **The board reads the description's run block** (#302): a small, versioned summary in an HTML
  comment GitHub does not display, with every step's name, who did it, its state, round and
  sentence, the review's verdict and the assumptions. No time and no cost (owner 2026-10-06): they
  stay in the row and go with it (§3). The tool is the only writer of the block; a person's edit to
  it is treated as damage, and nothing may rely on the block being there.
- **When a card has more than one pull request** (a run replaced under #289 leaves a closed one),
  the done card reads the merged one.
- **The run record page stays as it is.** `.kncode/runs/<id>.md` is already a trimmed account of
  the run in git; it is in the pull ref, cleared from the branch at landing, and nothing reads it
  back (`RunRecordFile`).

The owner asked for trimmed run data to go to GitHub *as commits*. The step commits already carry
it, with their trailers and words files; the block in the description is what the board reads; §5
would add a pointer on `main`.

### 3. What goes up is trimmed before it is pushed

Only what a reader needs leaves the computer. The live transcript is never stored: it is in memory
only. Time, cost, tokens and every move stay in the runs database (the run's steps, `StepMoves`,
`StepCosts`) and are deleted with the row, for good.

**Proposed: no model reads the run to summarise it.** One builder in the tool turns a run into its
record from the fields the run already holds, from a fixed list. The sentences are the steps' own,
cut to one line, and the block fits within a set number of characters, which #302 sets. The block,
the run record page and anything written into the squash commit (§5) are renderings of that one
record, so they cannot disagree. Why not a model's summary: it would read differently every time
it ran, and it would make the record depend on a model being available at the moment the pull
request is written. What it costs: a cut made by rule can drop an event a person would have called
important.

### 4. Every attempt is kept, so the record grows with retries

**Checked on 2026-10-07: a retry never force-pushes.** The only pushes are a plain `git push
--set-upstream origin <branch>`, in `StepCommits` and `LandingStep`. Nothing in the backend runs
`git reset`, a rebase, an amend or a force-push on a run's branch. The only ref the tool deletes is
a run's own branch, when a run that never merged is discarded. A retry first commits whatever the
ended attempt left behind, with its outcome, attempt and cause
(`RunCoordinator.CommitLeftBehindAsync`). It then puts the step's starting files back with
`read-tree`, commits them as `Retry <step> <card> — attempt <n>` (`RunCoordinator.GoBackAsync`;
ADR-003 calls it the Resume commit), and pushes.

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

## What it costs, honestly

- **The description is the weakest of the three places** (the description, the pull ref, `main`).
  A person can edit the block away. The reader then draws the card stop alone (#302), and the pull
  ref still holds everything.
- **GitHub's keeping of pull refs is a behaviour, not a promise.** If that changes, the full record
  goes with it, and only the description and `main` are left.
- **A merged run's cost goes with its row.** Deleting a row deletes its `StepCosts` and
  `StepMoves`, so the cost and token queries across runs (`RUN_STORE_DESIGN.md` §14) see only runs
  that have not merged. The owner chose to keep cost off GitHub (#302); whether it is kept anywhere
  else is open below.
- **The run board loses merged runs.** It lists what the runs database holds, so after §1 it shows
  only runs that have not merged. A merged run is read from its done card (#302) and its pull
  request. No card builds a history list from GitHub.
- **A failed run is not seen from another computer**, until something carries a run that never
  opened a pull request.
- **People also commit to a run's branch.** #307's pull ref has nine commits pushed by hand after
  the run, one of them a merge of `main`. A `Run-Id` trailer is not enough to tell a step: the
  landing's cleanup commit, a retry's commit and a left-behind commit carry one too. A reader takes
  a commit as a step's ending only when it has `Step`, `Step-Position` and `Outcome`, and reads the
  `Attempt` trailer to tell a left-behind commit from the attempt that followed it.

## What it changes in the cards

- **Order: #302 first, then #90 rewritten.** Deleting rows before the block is written and read
  would lose history everywhere.
- **#302** builds the block in §2. It also sets the block's character budget, and carries the
  attempts count in §4 once that is agreed.
- **#90** keeps the row under "Decided — do not reopen". §1 reverses that for a merged pull
  request, so its scan, its tests and its Done-when all change, not just one rule. Its scan also
  misses a run that is paused, failed or cancelled with a draft pull request open, which a person
  can still merge on GitHub.
- **#91** says the row stays and that deleting a stored run is still open in epic #67. It needs
  the same edit.
- **Epic #67**: its open question, *whether a stored run is ever deleted*, is closed by §1.
- **New, once agreed:** the record builder in §3; the squash trailers in §5; and the description's
  "Reading it back" section pointing at `pull/<n>/head` instead of the deleted branch.

## Still open

- **What does the trimming.** Fixed code, as §3 proposes, or a model's summary. The owner wants to
  talk it through.
- **The trimming rules in full**: which fields, and which word and character budgets.
- **Whether the owner accepts GitHub's unpromised keeping of pull refs**, or wants a second copy
  somewhere for the runs that matter.
- **Whether cost and tokens outlive the row.** `RUN_STORE_DESIGN.md` §12 says the measurements
  outlive any run; deleting a merged run's row removes them. Keep `StepCosts` past the row, or
  accept that they go.
- **A pull request closed on GitHub without merging.** A close the tool makes (Discard, #89;
  starting the card again, #289) already deletes the row. #90 releases the folder for a closed
  pull request and keeps the row. Whether a person's close deletes the row is not decided.
- **What the block shows for a step that ran twice.** The sentence is the step's `Detail`, which
  the row holds for the last attempt only. The earlier attempt's words stay in the pull ref.
- **Other hosts.** GitLab documents that a merge request's `refs/merge-requests/<iid>/head` is
  deleted 14 days after the merge request closes or merges, so §2's full record would not survive
  there as it stands. Azure DevOps documents nothing about how long it keeps a pull request's refs
  or commits. Decided with #131.
