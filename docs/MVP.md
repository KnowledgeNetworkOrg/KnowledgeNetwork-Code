# MVP — what "self-sufficient" means

Status: **4 of 4 capabilities done. The done-test is not yet met.** Last checked 2026-09-11.

All four capabilities exist. The test below still fails on five words of itself — *without
opening a terminal* — because starting the tool takes two of them, one for the engine and
one for the browser-side server. That is issue #58, and it is the only thing between here
and the bar as written.

This is the **first of the three parts** described in `VISION.md` — orchestration —
working end to end. Nothing from the other two parts, verification and drawing what
changed, is in the MVP. That ordering is deliberate: both of those improve a loop that
does not exist yet.

## The test

The tool is self-sufficient when this is true:

> Open the app, see your real board, pick a card, press go, watch the agent work,
> and end up with a pull request — **without opening a terminal**.

That is the whole bar. Not "useful", not "impressive" — just that the loop closes
inside the tool. Anything that still needs you to drop to a shell is a hole in the
MVP, and anything past that line is not the MVP.

## The four capabilities

### 1. See the board — **done**

The app reads a GitHub project board and draws it as columns.

The board is a **projection, never a copy**. Every card is an issue, pull request
or draft item that GitHub already owns. There is no local task table, so there is
nothing to reconcile and nothing that can drift. Column order comes from the
project's own Status field, which is why empty columns still appear: an empty
"Ready" is information.

Syncing is a poll every thirty seconds. Webhooks are phase two and change the
*trigger*, not the design.

Project boards are reachable only over GitHub's GraphQL API — REST does not cover
them at all — so this drives the GitHub CLI, which is already authenticated,
behind an interface that can be swapped for a library later.

What is not built yet is sketched into modules, with a recommended build order, in
`MODULES_DESIGN.md`.

### 2. Run an agent on a card — **done**

Pick a card, get an isolated copy of the repository, launch Claude Code inside it
pointed at that card's issue.

Isolation is per task. Two agents running at once must not see each other's edits,
which means a separate working copy each, not a shared one. Asking for a workspace
yields a fresh checked-out copy on a branch of its own, releasing one leaves nothing
behind, and running the same card twice is ordinary rather than a collision.

**The agent runs inside it, in three steps**, added 2026-09-08. It reads the card and
writes a plan; it makes the edits; then it works out how the repository builds and tests
itself and runs that. Each step ends in a commit **the tool writes, never the agent**,
carrying fields git itself can read back — which run, which step, which card, which
agent, and whether it succeeded. The branch is therefore the record of what happened,
with no second store to keep in step.

The card's own words reach the agent through a small second reader that fetches the
issue body and its comments. The board query does not fetch them, because drawing a card
never needed them.

Two guards matter more than the rest. **An agent that reports success having changed no
files fails the step**, because only the working copy can answer whether anything really
moved — whether a model edits through the shell or through the file tools is the model's
own habit, so its own account of itself cannot be trusted for this. And **running out of
allowance is not the card failing**: it is named as its own outcome, because a run
stopped by a full quota failed for a reason with nothing to do with the work.

### 3. Watch it work — **done 2026-09-11**

The agent's output streams to the browser while it runs, so a run is something you
observe rather than something you wait for.

Landed in #61, which arbitrated between two complete implementations of the same card
after it was accidentally run twice. Opening one of a run's three agent steps on the run
board shows that step's own transcript — what the agent said, each tool it used and what
came back, and any refusal, shown as the ordinary expected thing it is rather than as an
error. The transport is server-sent events at `GET /api/runs/{id}/events`: a tab that
opens mid-run gets everything so far and then the live tail, and a tab that falls behind
is disconnected rather than being allowed to slow the run down — it reconnects by itself
and re-reads. Prepare and land have no transcript, because a scripted git or GitHub
action has nothing inside it to show.

This is only possible because the Claude Code CLI can stream structured events as
it goes. The blocking mode returns one blob when everything is over, which would
make this a waiting tool instead of a monitoring one.

**That assumption is no longer an assumption.** It was the riskiest thing in this plan, so
it was checked before anything was built on it (issue #29). Events arrive throughout a
run, not at the end, and they are legible enough to follow — the agent saying what it is
about to do, each command it runs, each result. A person watching learns something.

Three things the check changed. Token-by-token output should be on: without it a run goes
silent for eight seconds at the end while the agent writes its closing answer, and a silent
screen is indistinguishable from a broken one. What a run *changed* cannot be read off the
events reliably — Opus edits files through the shell while Sonnet uses the file tools — so
only the working copy knows for certain. And the real ceiling on a board full of cards is
not money but allowance: on a subscription the runs are not billed, they simply stop when
the window is full, and every run reports how much of it is left as it goes.
`MODULES_DESIGN.md` modules 1, 5, 6 and 8 carry the detail.

### 4. Land the result — **done**

Commit, push, open a pull request, and move the card on the real board.

**Built 2026-09-10.** A run that changed something ends with its branch pushed and a
pull request open against the branch it was cut from, linked to the card so that
merging it closes the issue. The body carries what each step did, the guesses the
agent wrote down as it went, and the one git command that reads the run's structured
history back out of the branch.

**Two refusals matter as much as the thing itself.** A run that changed nothing opens
no pull request, and says so rather than finishing silently — a board showing a
finished run with no pull request and no reason is one nobody can read. A run that
failed opens none at all. Neither is inferred from what the agent said: what a run
changed is asked of the working copy, because whether a model edits through the shell
or through the file tools is the model's own habit.

**The agent edits files and nothing else.** Every git and GitHub operation is
deterministic code that we wrote. The agent is never asked to decide whether to
commit, what branch to use, or when to open a pull request. This rule was reached
independently in the sibling `KnowledgeNetwork` repository's Python pipeline,
which hard-blocks the agent from running git, gh and docker at all.

**Writing card status back is the first thing in the whole tool that changes GitHub.**
A run says two things to the board: the card is taken when it starts, and it is ready
to look at when a pull request opens. It never says Done — merging the pull request
closes the issue and the project's own automation moves the card, which was confirmed
by watching it happen rather than assumed.

**Which column each of those means is the board owner's to choose, and unset by
default.** "In review" is a column on the board this tool was built against and on
nobody else's necessarily, so the moments belong to the tool, the names belong to the
board, and the settings page is the join. A tool nobody has configured rearranges
nobody's project. A run that fails is unmapped even so: moving somebody's card
backwards because a machine had a bad minute is worse than leaving it alone.

## What supports those four

**Somewhere to record what happened.** Which agent ran, when, against which card,
what it produced, where its working copy was, which pull request came out. This is
*execution* history — it is emphatically not task state, because GitHub holds
that.

~~There is currently no storage of any kind.~~ **Superseded 2026-09-11 —
`ADR-002-remembering-runs.md`.** The rule said: build the runner first, then store what
it turns out to produce, because guessing a schema before watching a single real run is
exactly the pre-design this project moved away from. That was a decision with an exit
condition rather than a permanent one, and the condition has been met — runs now exist and
have finished end to end. A machine shutdown with runs in flight then lost everything this
tool owned. Runs are kept locally from here; the decision record says what is stored and,
just as deliberately, what is not. Building it is issue #55.

## Deliberately out

- **Claude Design integration.** The eventual intent is to orchestrate between
  GitHub issues and Claude Design. While this tool is at conception stage it stays
  isolated. Do not wire it in and do not design toward it.
- **Every other agent CLI.** Claude Code only. Codex as a reviewer is the most
  likely second, and it is still not first.
- **Drawing what changed.** The Roslyn analysers stay parked. Turning an agent's
  code changes into a picture is the *third part of the vision*, not part of the
  MVP — there is nothing to draw until agents are producing changes here.
- **Gated verification.** Checking an agent's work before it counts is the *second
  part of the vision*, and the only working version of it lives in the sibling
  `KnowledgeNetwork` repository. The MVP stops at opening a pull request; a human
  reviewing it is the gate for now.
- **A workflow engine.** This one is out permanently, not merely deferred. The gated
  *shape* — build, verify, review, approve, merge — is worth keeping. A second
  durable state machine is not: issue → branch → pull request → review → merge
  already is one, and GitHub runs it.

## Where work is tracked

The board this tool reads is the board this tool is built on:
<https://github.com/users/alwaysmiddle/projects/2/views/1>

Its Status column — Backlog, Ready, In progress, In review, Done — is the kanban.
Issues in this repository are the cards.
