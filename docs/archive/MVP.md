# MVP — what "self-sufficient" means

> **Archived 2026-09-18 — the MVP is complete, and this is no longer the boundary.**
> This file defined the first part of the premise (see `docs/VISION.md`) and tracked it
> to completion. That phase is over: the tool is no longer judged against this document,
> and `CLAUDE.md` no longer sends anyone here. It is kept as the record of what
> "self-sufficient" was taken to mean and what was built to meet it. Do not read it as
> current scope.

Status: **4 of 4 capabilities done, and the last gap in the done-test is closed.** Last
checked 2026-09-11.

The test below used to fail on five words of itself — *without opening a terminal* —
because starting the tool took two of them, one for the engine and one for the
browser-side server. As of 2026-09-11 it takes one double-click on `start.cmd`, which
checks the machine, starts both halves, waits for each to answer and opens the board.
That was issue #58, and it is done.

**What that means, stated carefully.** Every step of the test now exists and each has
been checked on its own. The test has *not* been walked start to finish in one sitting
since, because the last steps put a real agent on a real card and spend allowance — so
that is a decision for whoever owns the allowance, not something to be claimed here. The
honest statement is: nothing known is missing, and the end-to-end walk is unperformed.

The one-file start is **deliberately interim**. The settled answer for a desktop shell is
Electron, later. It should be read as the stopgap it is rather than quietly becoming the
plan — see the note at the end of this file.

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

Pick a card, get an isolated copy of the repository, launch a coding agent inside it
pointed at that card's issue.

**Two agents can do the work, and the choice belongs to the step**, added 2026-09-18.
Claude Code is the default and opencode is the second. A run carries only a default agent,
while each step may name its own agent and model, which is what lets a reviewer be a
different agent from the one that wrote the code
(`ADR-006-agent-identity-is-per-step.md`). The central rule — the agent edits files and
nothing else — holds for every agent and every model.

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
just as deliberately, what is not. ~~Building it is issue #55.~~ **Built 2026-09-16** as #68,
#69 and #70.

## How it starts — interim, and recorded as such

Built 2026-09-11 for issue #58. Double-clicking `start.cmd` checks the machine, compiles
the engine, starts both halves, waits for each to genuinely answer, opens the board, and
prints what it started and where. Closing that window stops both.

**It asks whether the tool is already running before it compiles anything, added 2026-09-12
for issue #64.** A running program holds its own program file open, so compiling on top of one
fails — and it fails saying the source is broken, which is the one thing that is not true. The
question has to come before the compile, because any check after it is already too late. When
something is there the start **hands over**: nothing is rebuilt, no second engine is started,
and the board already running is simply opened. That is the shape Electron's own
single-instance lock takes, which matters because Electron is where this is going, and it is
the same courtesy the engine already extends to a page server it did not start. The running
engine is *asked* where its board is rather than the address being assumed, because that
address is a setting its owner can change — which is why the one piece of this that lives in
the engine, and so survives the script, is that question. Should a held file reach the
compiler anyway, its complaint is translated into a sentence naming the real cause instead of
being printed as a build failure.

**The engine answers with three states, not two, and the middle one is the point.** A board
that is *serving* can be handed over to. A board that is *starting* has not come up yet and
wants waiting for — seconds normally, minutes on a machine installing the browser-side
dependencies for the first time. A board that is *absent* means that engine is serving none,
and the honest advice is to close it and start again. Collapsing starting into absent would
tell somebody to close a window four seconds before it was going to work, which costs them the
session they already had; and the moment a start is least visible on screen is exactly the
moment somebody double-clicks a second time.

**It opens one window with two panes**, engine on the left and the page server's output on
the right, using Windows Terminal's own splitting. Nothing here draws a split view: a
redrawn region is not a terminal, and you would lose scrollback, selection and search —
the things you actually want from a log. A machine without Windows Terminal falls back to
one window with the page server's lines tagged.

That choice forced a real trade-off worth recording, because it will come up again in any
desktop shell. **Owning a process and displaying it cannot both belong to the terminal.**
For Windows to guarantee the page server is torn down with the engine, the engine must be
its parent; for its output to appear live in a pane, the terminal must be. The resolution
is to separate *owning* from *displaying*: the engine owns it and hands its output out
over a connection, and the pane holds that connection open for as long as it is there.

**The first attempt handed it out through a file, and the file was the mistake.** A file
outlives the session that wrote it, so a pane opening on one showed every previous session
stacked above the current one — and the arrangement needed a rule to keep working at all,
that a log must never be rotated underneath a live reader. A stream keeps nothing, so
there is nothing to show by accident and no rule to remember. It is also the one part of
this whole startup story that is not thrown away later: a desktop shell reads the same
stream, and only the thing drawing it changes.

**Both halves' output is also kept** beside the settings and working copies, but nothing
displays those files any more — they are the copy you come back to afterwards, with the
colour instructions taken out so they read in an editor. These are the tool's own health
and nothing to do with `ADR-001`/`ADR-002`, which govern what a *run* records; that
distinction is deliberate and should be preserved.

**This is a stopgap and is written down as one so that it cannot quietly become the plan.**
The settled answer for a desktop shell is Electron, later. Three things about the shape it
took are worth keeping when that day comes, because they are the reasons it is not a script:

- **Stopping is enforced, not requested.** The page server is placed in a Windows process
  group marked to be torn down with the engine. A closed window or a hard kill cannot leave
  it behind holding its address. That guarantee is reachable from the engine and not from a
  shell script, which is what decided the language.
- **A page server it did not start is left alone.** Reusing one that is already running
  keeps browser state across the constant engine restarts of ordinary development, and means
  this start never stops something it does not own.
- **The order is the order a desktop shell needs too** — check, start the other half, wait
  for a real answer, then show it. Written in the engine it is inherited by whatever wraps
  it; written as a script it would be thrown away.

What it deliberately does **not** do: prepare a local database. ~~There is not one yet — that
is issue #55 — and inventing a shape for it here would be storing on speculation, which
`ADR-002-remembering-runs.md` rules out.~~ **Changed 2026-09-16:** there is one now, built as
#68, #69 and #70. This script still does not prepare it, because the tool creates its own
database file and table the first time it starts.

## Deliberately out

- **Claude Design integration.** The eventual intent is to orchestrate between
  GitHub issues and Claude Design. While this tool is at conception stage it stays
  isolated. Do not wire it in and do not design toward it.
- **Every other agent CLI beyond Claude Code and opencode.** A third is not
  scheduled; Codex as a reviewer remains the most likely candidate. Which agent runs
  a card, and setting an agent up on the machine, are live work — `#122` and `#114`.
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
