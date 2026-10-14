# ADR-005 — What a run holds, and when it lets go

Decided 2026-09-16. Status: **accepted; the cards are #90 and #91.** **Amended 2026-10-07 by
`ADR-011-a-runs-lasting-record-is-its-pull-request.md`:** *the row stays* no longer holds once a
pull request has merged or closed, wherever that happened. The rows and rules it changes are marked
below.

This record fills a gap rather than reversing anything. `archive/MODULES_DESIGN.md` §3 decided that
releasing a working copy is unconditional *"and whatever sequences a run decides whether to call
it."* Releasing was built. The job of deciding when to call it was never given to anything except
Discard.

## The problem

Nobody presses Discard on a run that went well. They merge its pull request and archive its
card, and the run keeps everything it was holding, forever.

Measured on 2026-09-16: four runs whose pull requests had merged still held a working copy each
and a local branch each. The working copies came to **940 MB**. The run behind each one had long
since been forgotten, because they predated the runs database. They were removed by hand.

The size was the surprise. A checkout of this repository is about 3 MB. The rest of each copy,
about 250 MB, is the front end's downloaded packages (about 160 MB) and compiler output (about
100 MB), because a run installs and builds inside its own copy so that it can check its work. That
is the price of isolating runs from each other, and it will be paid on every run, so something has
to take the copies away again.

GitHub's side was not clean by itself either. The repository setting that deletes a branch when
its pull request merges was **off** at the time. The merged branches had been deleted on GitHub
by hand. (It was turned on here on 2026-09-17. The decision below does not lean on it, because
it may be off on anyone else's repository.)

## What a run holds

| What | Where | Needed for |
| --- | --- | --- |
| the working copy | disk, about 250 MB | the agent working; resuming a failed or cancelled run (ADR-003 §3) |
| the local branch | the shared clone | nothing beyond the GitHub branch — every step is pushed (ADR-003 §1) |
| the branch on GitHub | GitHub | reviewing the pull request; the record of a run with no pull request |
| the live transcript | the tool's memory, up to 4 MB | watching a run. Already lost on any restart (ADR-001) |
| the pull request | GitHub | the permanent record |
| the row | the runs database | ~~the run board's history~~ the run board, until the pull request merges or closes (ADR-011) |
| the card | the project board | the person's own housekeeping |

**The principle: keep the history, let go of what the run holds, and let go only once nothing can
come back for it.** The row, the pull request and the card are history. *(Since ADR-011: the
row is working memory until the pull request merges or closes.)* The working copy, the
local branch and the transcript are holdings. The GitHub branch is a holding once a pull request
page carries the same commits, and history when nothing else does.

## The decision

What a run lets go of depends on how it ended.

| How the run ended | What it lets go of | When | Card |
| --- | --- | --- | --- |
| working, or idle | nothing | — | — |
| finished, pull request open | nothing | — | — |
| **pull request merged or closed** (ADR-011: merged on any ended run; closed on a finished run) | ~~working copy, local branch, transcript, GitHub branch~~ everything, row included, as Discard does; a merged pull request is left untouched | ~~at startup, and when the run board opens~~ at startup, and on the board's 30-second poll of GitHub | #90 |
| **finished, no pull request** | working copy, local branch, transcript. The GitHub branch stays: it is the only record of why nothing changed | ~~the same~~ once it ended a set number of days ago, at startup (ADR-011) | ~~#90~~ #91 |
| **failed or cancelled** | working copy, local branch, transcript, once it ended a set number of days ago. The GitHub branch stays | at startup | #91 |
| discarded | everything, row included; merged work untouched | when a person presses Discard | #89 |
| a folder no run names | the folder | at startup | #41 |

With these, every way a run can end has an owner.

### The rules that make it safe

- **The trigger is the pull request merging or closing, never the card being archived.** A merge
  is a fact the tool reads from GitHub; archiving is housekeeping a person may never do, or may do
  first. A closed pull request counts the same as a merged one: a person rejected the work, and
  GitHub keeps its commits on the pull request page with a one-click "Restore branch".
- **Nothing is released unless GitHub already has the same tip.** Every step is pushed, so a local
  branch ahead of GitHub means a push failed, and then the local copy is the only copy.
- **Nothing an attempt did is thrown away** (ADR-003). Before a failed or cancelled run's working
  copy goes, whatever the agent left uncommitted is committed and pushed, the way resuming does
  first. If that push fails, the copy stays.
- **The tool deletes GitHub branches itself** rather than relying on the repository setting, which
  may be off anywhere. (It was turned on here on 2026-09-17, after this was decided. That changes
  nothing: the tool still cannot assume it.) *Since ADR-011: for a merged pull request the tool
  leaves the branch to the repository's setting, as the merge button does; a closed one's branch
  it still deletes.*
- ~~**The row stays.** A released run stays on the run board.~~ **Superseded 2026-10-07 by
  ADR-011 for a merged or closed pull request:** the row goes with everything else. For a run whose
  row stays (failed, cancelled, or no pull request), clearing its working-copy folder on the row is
  the whole record that it holds nothing: no new column, and nothing stored "in case".
- **No timer of the tool's own.** ~~Startup and the run board opening are the only triggers.~~ For
  a merged or closed pull request the triggers are startup and the board's existing 30-second poll
  of GitHub (ADR-011). Expiry is measured in days and is checked only at startup.

### The one setting

**Release a failed or cancelled run's working copy after this many days**: 14 by default, 0 for
never, on the settings page. The owner chose this over the recommendation that was put to them,
and one alternative was ruled out without being put.

- **Never release automatically, and show how much disk each ended run holds** — the recommendation.
  Safest, but it leaves the cost to be noticed.
- **Release immediately on failure.** It would make every failure unresumable, which defeats
  ADR-003's resume.

Releasing forfeits resume and nothing else. Run again on the card is always there, and the branch
on GitHub keeps what the attempt produced.

## What is deliberately not here

- ~~**Deleting a stored run.** Whether a row is ever deleted, and by age, count or hand, stays open
  in epic #67. Releasing holdings does not answer it.~~ **Answered 2026-10-07 by ADR-011:** the
  row goes once its pull request merges or is closed.
- **Archiving cards.** Always a person's choice, one card at a time (#86).
- **Shrinking what a run costs.** Sharing downloaded packages or build output between working
  copies is a different lever, and a riskier one, because isolation is the point of a working copy.
  Not needed while teardown exists.
- **The shared clone of each repository.** A few megabytes per repository, and reused by every
  run. A clone left behind when a repository stops being configured, like the one from before this
  repository moved to its organisation, is removed by hand.

## Still open

- ~~**Whether releasing should also happen when a pull request merges while the run board is
  already open.** #90 checks when the board opens, not while it sits open. Revisit only if merged
  copies are seen lingering in practice.~~ **Answered 2026-10-07 by ADR-011:** yes, on the board's
  30-second poll.

## Addendum — merging from the run board, 2026-09-19

**What changed.** A run whose pull request is open can now be merged from its row on the run board.
The button asks once, merges with squash (this repository allows only that), reports a new moment —
*the pull request is merged* — whose column the owner sets on the settings page, and then disposes
of the run the same way Discard does, **row included**.

**What it reverses.** The rule above, *the row stays*, was written for a merge the tool merely
observed. This button makes the tool the thing that ends the run, and it ends it through Discard,
which this same record already says deletes the row. So a run merged from the run board does not
keep its row.

**What it does not change.** A run whose pull request merges elsewhere — on GitHub, by another
person, or before the tool looks — is still handled by the #90 path: its holdings are released at
startup or when the board opens, and its row stays, exactly as decided above. The reversal is
scoped to the button. **Since 2026-10-07 (ADR-011):** no longer scoped. A merge made anywhere
deletes the row, and a pull request a person closes is treated as a Discard.

**Why.** The problem this record opened with is that nobody presses Discard on a run that went
well. Leaving the row behind after a merge the tool itself performed would rebuild that problem for
the deliberate case: a row the person must clear by hand, sitting among the ones that count. The
merge is the end of the run; the button is how a person says so.

**What still holds.** Nothing an attempt did is thrown away (ADR-003): every step is pushed, and
the pull request page remains the permanent record of the work. The GitHub branch is deleted, but
by the merge itself here, since this repository deletes a branch when its pull request merges.

**The tension is deliberate.** This is a reversal the tool's owner asked for, not a drift. The
alternative — merge and leave the row — was considered and set aside.

**Since #89 (2026-10-05).** Discard also undoes what a run published. The merge's discard skips
that undo: it knows it just merged, and a merged pull request, its branch and its card are never
touched. It also holds the run's one-writer slot, so a Discard pressed at the same moment cannot
undo what is being merged.
