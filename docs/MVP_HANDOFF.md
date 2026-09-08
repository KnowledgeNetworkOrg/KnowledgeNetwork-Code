# Handover — building the MVP from here

**Written 2026-09-08.** This is a bridge document, not a design document. It says where the
tool actually stops today, which five cards close the gap, in what order, and which traps are
worth knowing before walking into them.

Read `CLAUDE.md` first for what this repo is, then `docs/MVP.md` for what "finished" means.
This file assumes both and does not repeat them. `docs/MODULES_DESIGN.md` sketches the pieces;
`docs/ADR-001-step-commits.md` decides how one step of a run hands work to the next. Both are
still current.

## Where the tool actually stops

**Updated 2026-09-08.** A run has five steps — **prepare, understand, change, check, land**.
**Four of them now do something**; only landing is missing.

Pressing **Run** on a card creates a run, makes an isolated copy of the repository, cuts a branch
for it, and then sends an agent through three steps inside it: plan the card, make the edits, run
the repository's own build and tests. Each ends in a commit written by the tool. Landing — pushing
the branch, opening a pull request, moving the card — is still missing, and is drawn on the run
board, correctly, as not reached. That is deliberate: a board is only worth anything if unreached
steps are visible.

Measured against the MVP's own test — *open the app, see your real board, pick a card, press
go, watch the agent work, end up with a pull request, without opening a terminal* — everything
works except *watch* and *end up with a pull request*.

Two absences remain, confirmed by reading the code rather than the docs:

- **Nothing carries the agent's output to the browser.** The streaming reader exists and the
  events are translated into this project's own words, but they go to the log. A person watching
  a run in a browser is card #33.
- **Nothing writes to GitHub, and git stops at the run's own branch.** The board client only
  reads. The git runner can commit inside a working copy but has no push or pull-request
  helper.

## The five cards, in build order

All five are on the project board in Backlog, sized and prioritised. Nothing is stranded off
the board.

| Order | Card | Size | What it unblocks | State |
| --- | --- | --- | --- | --- |
| 1 | **#30** stream a running program's output as it arrives | M | everything agent-shaped | **done 2026-09-08** |
| 2 | **#31** the agent steps — understand, change, check | L | a run that actually changes files | **done 2026-09-08** |
| 3 | **#35** land a finished run as a pull request | M | the loop closing at all | next |
| 4 | **#36** write the card's status back as a run progresses | S | the loop closing *visibly* | |
| 5 | **#33** watch a run live in the browser | M | a run being watchable rather than waited on | |

**Why #33 last, when the MVP test says "watch the agent work".** It is a recommendation, not a
settled decision, and the board's priorities do not choose between them. The argument: after
#31 there is an agent making real changes with nowhere for them to go, and every run strands
work on disk. #35 and #36 together are medium plus small and close that. #33 is medium on its
own and makes the tool *pleasant* rather than *complete*. And #31 does not need #33 to be
built — #30 hands you the events, and printing them to a console while developing is enough to
debug an agent step.

The counter-argument, if you want it: a large card is easier to debug with a live view, and
#33's own description says it is waiting work rather than thinking work. Either order works.
Only #30 → #31 is a hard dependency.

**#33 has already eaten two other cards** — the fan-out to several browser tabs (was #32) and
opening a step to see inside it (was #34). Three descriptions of one missing feature are now
one card. Do not go looking for the originals.

**#36 got smaller on 2026-09-07.** The project's *Item closed* automation was switched on, so
merging a pull request closes the issue and GitHub moves the card to Done by itself. The tool
writes only **In progress** at the start and **In review** when the pull request opens. It
never writes Done.

**That last link was confirmed on 2026-09-08.** Merging the pull request for #30 closed the issue
and GitHub moved the card from Backlog to Done by itself, with nothing in this tool writing to the
board. So #36 really does stop at **In progress** and **In review**; the third transition is not
this tool's to make.

## Verified on 2026-09-08

Run, not read:

- `claude` **2.1.265** — every flag of the launch line recorded in #31 still exists and was run
  against this version on 2026-09-08. The documents that say 2.1.263 were written a version ago;
  nothing about the line changed.
- `gh` **2.95.0**, logged in as `alwaysmiddle`, token scopes include `project` and `repo`.
- .NET **9.0.317**, Node **22.23.1**, npm **10.9.8**.
- The project board holds **14 items**, seven open and all seven in Backlog.

Verified earlier in the same session, by rendering the pages in a headless browser and looking
at them: all three screens draw correctly against the live board, the frontend type-checks, and
the linter is clean.

**Verified 2026-09-08 by running it:** a real agent goes through plan, edit and check inside a
throwaway repository, and the tool writes a commit after each — trailers included, read back with
git's own trailer parser. That test is in the orchestration suite and is off unless asked for
(`KN_RUN_AGENT_TESTS=1`), because it spends allowance. It took 31 seconds.

**Still not verified:** a run started from the *browser*, going through the whole coordinator
against the real board. The sequencing has its own tests with the agent replaced by a stand-in;
what has never been watched is a person pressing Run and a real agent finishing.

## Rules that must not break

**The agent edits files and nothing else.** In #31 this stops being a convention and becomes an
argument passed at launch, denying the agent git, the GitHub CLI and docker. Every one of those
actions is deterministic code elsewhere. The trust boundary in a run falls exactly on step
edges, never inside one.

**GitHub owns task state; this tool owns run state.** They never write the same field. The board
is a projection, so it cannot drift. Nothing here may become a second board.

**Column names belong to whoever owns the board.** Since the settings page made them
configurable, no code may key off a column being called "Done". Ask GitHub for the issue's
state — OPEN, CLOSED or MERGED — which every card already carries.

**The tool never handles a typed password.** It relies on the machine's existing credential
helper, so no secret lives in this codebase.

## Traps worth knowing

**A stale browser tab will lie to you.** The development server swaps changed code into an
already-open tab rather than reloading it, so a long-lived tab can end up holding a mix of old
and new. This cost real time once: a page looked broken and nothing was wrong with it.
Hard-reload with Ctrl+Shift+R before believing a UI bug.

**You can look at the app without a person.** Headless Chrome renders a page to a PNG that can
then be read directly:

```bash
"/c/Program Files/Google/Chrome/Application/chrome.exe" --headless=new --disable-gpu \
  --hide-scrollbars --virtual-time-budget=8000 --window-size=1600,1000 \
  --screenshot="C:\path\out.png" http://localhost:5173/
```

This is how the three screens were checked. It is far better than assuming.

**Do not assume one streamed event arrives in one read.** The spike's throwaway harness read
line by line because it was throwaway. A large file read could cross a buffer boundary and
silently produce a broken event at the exact moment a run gets interesting. Buffer and split on
newlines, and say something when a line does not parse rather than dropping it.

**A refusal is not an error, and running out of allowance is not the card failing.** Both arrive
as ordinary events during a run and both need their own word in the vocabulary.

**What a run changed cannot be read off the events.** Opus edits through the shell, Sonnet uses
the file tools — it is the model's habit, not the CLI's. Only the working copy knows. Every
"did this run change anything" guard must check the working copy.

## Decisions waiting on a person

- ~~Whether `check` runs a build and tests in a repository that does not say what to run~~ —
  **answered provisionally 2026-09-08 while building #31.** The brief tells the agent to work it
  out from the repository itself, and to say PASS or FAIL. See the addendum to ADR-001. Revisit
  after watching it get this wrong on a real repository.
- ~~Whether a failed `check` sends work back to `change`, or simply ends the run~~ — **answered
  provisionally 2026-09-08: it ends the run.** A failed step stops and leaves a commit somebody
  can look at. Automatic retry rules should come from watching real failures, not from guessing.
- Whether `land` says something when it correctly declines to open a pull request. A run that
  produced no changes is not a failure, but a board showing it finished with no pull request and
  no explanation is a board that lies quietly.
- Whether the tool writes **In progress** when a run starts. The recommendation in #36 is yes.

## Loose ends

- ~~**An uncommitted change sits on `main`**~~ — **closed 2026-09-08.** It stopped every card
  repeating the repository name, stopped finished cards offering a Run button, and fixed a
  footer that counted only runs still in flight. Merged as pull request #44.
- **Two merged branches still exist on GitHub** — `docs/spike-agent-streaming` and
  `feat/run-board-and-settings`.
- **`docs/MVP.md` still reads "last checked 2026-09-06".** Its count of one capability out of
  four is still correct; only the date and the existence of the run screen are behind.
- **One thing is missing and is not a card.** Starting the app takes two terminals, which
  quietly contradicts the MVP's own phrase *without opening a terminal*.
- ~~**There is no test project at all**~~ — **closed 2026-09-08.** There is one again, covering
  the orchestration code only, added alongside #30 because the streaming reader is exactly the
  kind of concurrent buffering code that breaks invisibly. It caught a real bug in its first run:
  a caller who stopped listening at the very first event left the program running forever.
- **Run history is in memory and is lost on restart.** That is a recorded decision rather than
  an oversight — guessing a schema before watching one real run is the pre-design this project
  moved away from. Revisit it once runs exist. Its one real consequence, working copies left
  behind after a restart, is card #41.
