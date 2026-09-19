# Handover — building the MVP from here

> **Archived 2026-09-18 — the MVP is complete.** This bridge document said where the build
> stood and which cards closed the gap, written while the MVP was in progress. Part one
> finished on 2026-09-11, so it is history: kept for the traps it recorded and how the
> ordering was decided. `docs/VISION.md` holds the premise; the board holds current work.

**Written 2026-09-08, updated 2026-09-10.** This is a bridge document, not a design document.
It says where the tool actually stops today, which cards close the gap, in what order, and which
traps are worth knowing before walking into them.

Read `CLAUDE.md` first for what this repo is, then the MVP's record at
`docs/archive/MVP.md` for what "finished" meant.
This file assumes both and does not repeat them. `docs/archive/MODULES_DESIGN.md` sketches
the pieces;
`docs/ADR-001-step-commits.md` decides how one step of a run hands work to the next. Both are
still current.

## Where the tool actually stops

**Updated 2026-09-10.** A run has five steps — **prepare, understand, change, check, land**.
**All five now do something.** **Since 2026-09-14** those five are the *default* list rather
than a fixed one (`docs/ADR-004-steps-are-an-editable-list.md`); the tool runs exactly them
until the cards under that record land.

Pressing **Run** on a card creates a run, makes an isolated copy of the repository, cuts a branch
for it, and then sends an agent through three steps inside it: plan the card, make the edits, run
the repository's own build and tests. Each ends in a commit written by the tool. Landing then
pushes the branch and opens a pull request against the branch the run was cut from, linked to the
card so that merging it closes the issue.

The card moves too, as of the same day: taken when the run starts, offered for review when the
pull request opens, and left alone when a run fails. Which column each of those means is chosen
on the settings page and unset by default, so the tool rearranges nobody's board uninvited.

Measured against the MVP's own test — *open the app, see your real board, pick a card, press
go, watch the agent work, end up with a pull request, without opening a terminal* — ~~everything
now works except *without opening a terminal*~~ **every part now exists, the last of them on
2026-09-11.** Starting takes one double-click on `start.cmd`. The whole test has not been walked
in one sitting since, because its last steps spend agent allowance; nothing known is missing.

~~**One absence remains** ... nothing carries the agent's output to the browser ... but they go
to the log.~~ **Closed 2026-09-11 by #61**, and the sentence above was wrong in one detail worth
correcting rather than deleting: the events did not go to a log. There was no log. They were
translated into this project's own words, read once by the code deciding whether a step passed,
and then discarded in memory. So the card was never "pipe an existing log to the browser" — it
was "stop throwing away what already arrives", which is what landed.

~~**What remains is not a card in this list.** Starting the tool takes two terminals ... That is
issue #58.~~ **Closed 2026-09-11 by #63.** Double-clicking `start.cmd` checks the machine, starts
both halves, waits for each to answer and opens the board. One detail is worth carrying forward:
the page server is put into a Windows process group that the operating system tears down with the
engine, so a closed window cannot strand it holding its address — the same class of leak as the
stranded working copies in #41, fixed here by not relying on an orderly shutdown at all.

## The cards, in build order

All of them are on the project board in Backlog, sized and prioritised. Nothing is stranded off
the board.

| Order | Card | Size | What it unblocks | State |
| --- | --- | --- | --- | --- |
| 1 | **#30** stream a running program's output as it arrives | M | everything agent-shaped | **done 2026-09-08** |
| 2 | **#31** the agent steps — understand, change, check | L | a run that actually changes files | **done 2026-09-08** |
| 3 | **#35** land a finished run as a pull request | M | the loop closing at all | **done 2026-09-10** |
| 4 | **#36** write the card's status back as a run progresses | S | the loop closing *visibly* | **done 2026-09-10** |
| 5 | **#33** watch a run live in the browser | M | a run being watchable rather than waited on | **done 2026-09-11** |

**#33 was run twice by accident and both runs finished**, so a person had to choose between two
complete pull requests for one card. #61 records the comparison; #56 is the missing guard that
let it happen. Not wasted: two independent attempts at one card from the same base commit is the
clearest read yet of where an unattended agent's judgement actually diverges.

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

- `claude` **2.1.269** on 2026-09-11 (**2.1.265** when this was written) — every flag of the
  launch line recorded in #31 still exists and was run
  against this version on 2026-09-08. The documents that say 2.1.263 were written a version ago;
  nothing about the line changed.
- `gh` **2.95.0**, logged in as `alwaysmiddle`, token scopes include `project` and `repo`.
- .NET **10.0.204** on 2026-09-11 (**9.0.317** when this was written; the upgrade landed in
  #49), Node **22.23.1**, npm **10.9.8**.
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

## Verified on 2026-09-10

Run, not read, while building #35:

- The solution builds with no errors on .NET **10.0.204**, and the orchestration suite passes
  **78 tests** with the usual 2 real-agent tests skipped. The front end type-checks, builds and
  lints clean.
- **A run's working copy can push.** The landing tests do it for real against a bare repository
  on disk, from a **worktree hanging off a shared clone** — which is the arrangement a run is
  actually given, and a different question from whether an ordinary clone can push, because a
  worktree keeps its remotes in the clone rather than in itself.
- **The pull request command is accepted by the real GitHub CLI**, argument for argument, with a
  full markdown body passed as a file. Checked with `gh`'s own dry run against this repository,
  which prints what it would have made and creates nothing. `gh` is still **2.95.0**.
- The API starts, lists its five endpoints, and answers `/api/Board` with live cards from GitHub.
- The project board has **5 open issues**, all in Backlog.
- **The mutation that moves a card is accepted by the live project.** The Status field and its
  five option ids came back unchanged from what #36 recorded on 2026-09-07.
- **A card really moves, through the running application.** A run was started from the API against
  a repository that does not exist: the card moved from Backlog to In progress the moment the run
  began, the run then failed at the copy step with a readable sentence, and the card was
  deliberately **not** moved backwards, because that moment is unmapped. The card was put back
  afterwards. No agent ran and no allowance was spent — the whole chain from a run's moment to
  GitHub is exercised before the first step that costs anything.

**Still not verified after #35 and #36:** a real run, started from the browser, that ends with a
real pull request and a card that has moved. Every part is exercised — the steps against a real
agent, the push against a real remote, the pull request command and the card mutation against
real GitHub — but never all of it in one go, by a person pressing Run. That is the one thing
left to watch, and the thing to watch *for* is the last link in the chain: whether merging the
pull request lets the project's own automation move the card to Done. Newly enabled, never
observed.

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

**Installed front-end packages can lose their executable folders.** Seen on 2026-09-10: `tsc`,
`eslint` and `vite` were all present under `node_modules` but each was missing its `bin` folder,
so every script failed with `Cannot find module ...in	sc`. Nothing about the code was wrong.
Delete `node_modules` and reinstall from the lock file rather than chasing it.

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
- ~~Whether `land` says something when it correctly declines to open a pull request~~ —
  **answered 2026-09-10 while building #35: it says so, and counts as finished rather than
  failed.** A run that produced no changes is not broken, and calling it broken would be a lie;
  finishing silently would be a quieter one.
- ~~Whether the tool writes **In progress** when a run starts~~ — **answered 2026-09-10 while
  building #36: yes, if you ask it to.** It is a moment the tool knows about and a column *you*
  name, unset until you set it. The argument that settled it: a person who picks up a card moves
  it to In progress, and the tool starting a run is that same act, so a teammate reading GitHub
  should see the card is taken. What stays off the board is *where in the run* it has got to —
  that is a fact about a machine and belongs on the run board.

## Loose ends

- ~~**An uncommitted change sits on `main`**~~ — **closed 2026-09-08.** It stopped every card
  repeating the repository name, stopped finished cards offering a Run button, and fixed a
  footer that counted only runs still in flight. Merged as pull request #44.
- ~~**Two merged branches still exist on GitHub**~~ — **gone, checked 2026-09-10.** The remote
  now holds `main` and one old analyser branch, `Refactor-Methods-Analyzer`.
- ~~**`docs/MVP.md` still reads "last checked 2026-09-06".**~~ **Fixed 2026-09-11:** it now
  reads 4 of 4 capabilities done, with the done-test still failing on the terminal count.
- ~~**One thing is missing and is now a card.** Starting the app takes two terminals~~ —
  **closed 2026-09-11 by #63.** `start.cmd` in the repository root starts the whole tool. Still
  explicitly interim: the settled long-term answer is a desktop shell, and both `docs/MVP.md` and
  the script itself say so in place, so the stopgap cannot drift into being the plan.
- ~~**There is no test project at all**~~ — **closed 2026-09-08.** There is one again, covering
  the orchestration code only, added alongside #30 because the streaming reader is exactly the
  kind of concurrent buffering code that breaks invisibly. It caught a real bug in its first run:
  a caller who stopped listening at the very first event left the program running forever.
- ~~**Run history is in memory and is lost on restart.**~~ **Reversed 2026-09-11 —
  `ADR-002-remembering-runs.md`.** It was a recorded decision rather than an oversight, and it
  said to revisit once runs exist. Runs exist, and a shutdown with runs in flight lost which
  pull request came from which run, what each step said, and where each working copy was. Runs
  are kept locally from here; ~~building it is card #55~~ **built 2026-09-16 (#68, #69, #70)**, and the
  stranded-working-copy consequence is card #41, which depends on it.
