# Modules — the pieces the MVP still needs

> **Archived 2026-09-18 — the MVP is complete.** This sketched the pieces the MVP still
> needed; part one finished on 2026-09-11. Kept as the record of how the modules were
> shaped and named. Current decisions live in the ADRs under `docs/`; `docs/VISION.md`
> holds the premise.

Sketched 2026-09-06. This is a **rough shape, not a contract.** It exists so the remaining
work has names and seams before anyone starts typing, and so the order of building is a
decision rather than an accident. Expect it to be wrong in detail; the first real agent
run is what corrects it.

Read the MVP's record at `archive/MVP.md` first — it says what "finished" meant. This says
what has to be built to get there.

`ADR-001-step-commits.md` decides how one step of a run hands its work to the next — each
step ends in a git commit. Modules 7 and 11 below are shaped by that decision.

## Where the code stands

One thing works end to end today: the board reads a real GitHub project and draws it.
Three pieces do that.

- Something that runs the GitHub command-line tool and hands back its output.
- Something that asks GitHub for a project board and turns the answer into columns of
  cards.
- A web endpoint serving that board, and a React page polling it every thirty seconds.

Since then, modules 1, 2 and 3 below are built: a shared process launcher, a git runner
sitting on it, and workspace provisioning sitting on that.

**Added 2026-09-07: the second board, and the first step of a run.** There is now a run
board in the browser whose columns are the five steps of `ADR-001`, a record of runs held in
memory, endpoints to start, read and discard them, and a coordinator that performs
`prepare` for real — a fresh copy of the repository on a branch of its own. The other four
steps are drawn and stay waiting, because nothing exists yet to perform them. That is the
point rather than a gap: a board whose whole value is showing steps before they run is best
proved by steps that are genuinely unreached.

**Added 2026-09-08: the agent's own three steps.** Modules 4, 5 and 6 are built — the task
brief that turns a card into instructions, the agent runner that launches Claude Code under a
stated configuration and denies it git, and the vocabulary that translates what it emits into
this project's own words. The coordinator now walks a run through `understand`, `change` and
`check`, each ending in a commit the tool writes. Module 1's streaming reader feeds it.

~~Still missing: anything that carries those events to the browser (module 8), and anything that
writes back to GitHub (modules 11 and 12).~~

**Added 2026-09-10: landing and write-back.** Modules 11 and 12 are built. A finished run pushes
its branch and opens a pull request, and a card's status is written back as the run moves.

**Added 2026-09-11: watching.** Module 8 is built. Every module in this sketch now exists. What
remains is not a module — ~~starting the tool takes two terminals, which is issue #58, and~~ ~~runs
are still held only in memory, which module 7 above now says is superseded and is issue #55.~~
**Built 2026-09-16:** runs are stored locally and survive a restart (#68, #69, #70).
Starting was closed the same day by #63: one double-click, deliberately interim, and deliberately
*not* a module — it is a way in to the modules below, and a desktop shell will replace it.

## The shape, in one picture

A run is a pipeline. Each stage is a module, and each arrow is a place a run can fail.

```
  card on the board
        |
        v
  [ workspace ]        an isolated copy of the repo, on a fresh branch
        |
        v
  [ task brief ]       the issue, turned into instructions
        |
        v
  [ agent run ]        Claude Code, editing files and nothing else
        |   \
        |    \__ events __ [ run record ] __ [ live stream ] __ browser
        v
  [ landing ]          commit, push, open a pull request
        |
        v
  [ board write-back ] move the card to "In review"
```

The left column is capabilities 2 and 4 in the MVP's record, `archive/MVP.md`; the branch
to the right is capability 3.

## The modules

### 1. A process runner that can stream

**Half built** — the collect shape below exists; streaming does not.

**What it owns:** starting an external program and giving back its output.

**Why it comes first.** The existing GitHub-CLI runner reads a program's entire output and
returns it once the program exits. That is right for `gh` and `git`, where you want the
answer. It is exactly wrong for an agent, where the whole point is seeing output *while it
is still running*. So there are two shapes, not one:

- **collect** — run to completion, hand back everything. Built: one launcher that both the
  GitHub CLI client and the git runner sit on, so the awkward parts — reading both output
  streams at once so a program cannot deadlock, the timeout, killing a hung process tree —
  exist once rather than once per tool.
- **stream** — hand back each line as it arrives, and keep going.

This is the single most important structural gap between what the repository has and what
the MVP needs, and it is easy to get wrong by trying to reuse the existing runner.

**Forces a decision:** whether the streaming shape is a second method on the existing
interface or a separate one. Recommendation — separate, because the two have genuinely
different lifetimes: one returns a value, the other returns a subscription.

**Verified on 2026-09-06 by a throwaway spike (issue #29): streaming works, and it is
worth watching.** The events genuinely arrive while the agent is working rather than in a
heap at the end. Across a fourteen-second run the sixteen events landed 4 / 7 / 3 / 2
across the four quarters of the run, the first at 1.1 seconds. Nothing here needs
redesigning: read the output a line at a time and every line is one complete JSON event.

The caveat is size, not timing — see module 8.


### 2. A git runner

**Built.**

**What it owns:** running `git` in a chosen directory and reporting what happened.

The same shape as the GitHub-CLI runner — arguments passed as a list so quoting is the
runtime's problem, a non-zero exit becoming a typed exception.

Two things it gained that the sibling did not need. It offers a second call that returns
the exit code instead of throwing, because several git commands answer a question by
exiting non-zero rather than by failing — `diff --quiet` exits 1 to mean there are changes,
which is an answer and not a fault.

And **a run can never stop and wait for a person.** Both of git's ways of asking are turned
off: its own text prompt, and the credential manager's sign-in window. A window is worse
than a failure, because it opens on whichever machine the server happens to be running on
— possibly one nobody is looking at — and until someone closes it the card still reads "In
progress", which is indistinguishable from working. Failing in under a second is recoverable;
hanging is not. Sign-ins already saved on the machine are still used, which is how pushing
works without a secret living in this codebase.

The other half of that bargain: **a failure has to be legible.** Git's own words are
accurate and useless to someone reading a board — `could not read Username for
'https://github.com': terminal prompts disabled` tells them nothing they can act on. So the
runner sorts the common failures into named causes — no sign-in, sign-in refused, no such
repository, no network, not a repository, git would not run — each carrying a sentence
saying what to do. Anything unrecognised falls back to git's own text, which is a normal
outcome rather than a bug.

**Why it is separate from the workspace module:** landing needs it too, and a thin process
wrapper is worth exercising on its own.

### 3. Workspace provisioning

**Built.**

**What it owns:** giving one task an isolated copy of a repository, and taking it away
afterwards.

Two agents running at once must not see each other's edits. That means a working copy
each. Downloading the repository again per run would be the obvious way and the wrong one,
so this keeps **one clone per repository as a cache** and cuts a **git worktree** off it
per run — an extra checked-out directory sharing the clone's history. The second run on a
repository therefore costs a checkout rather than a download. On this repository, which is
small at seven megabytes of history, the first took 1.4 seconds and the second 1.0.

The cached clone has no files checked out at all. Nothing ever works in it; it exists to
hold the history the per-run copies share, and checking it out would double the disk cost
to no purpose.

**The decisions, now taken:**

- **Worktree, not a clone per run.** Faster, far less disk, and the sunset reference
  implementation did the same. The risk is tooling in some target repository that dislikes
  worktrees — real but rare, and switching to a clone per run is a change to one class,
  because nothing above it knows how the directory was made.
- **Workspaces live outside the source tree**, under the platform's local application data
  folder by default, configurable. The same reason a build output folder is not committed:
  large, disposable, specific to one machine. A workspace inside the repository would also
  sit inside the repository being worked on, which is a class of confusion worth never
  having.
- **A failed run keeps its workspace by nobody releasing it.** Release is unconditional,
  and that is the entire policy — whatever sequences a run decides whether to call it.
  Keeping a workspace you want to look inside is then an ordinary outcome rather than a
  mode.
- **A branch name is readable and unique at the same time** —
  `run/28-give-each-run-its-own-copy-of-the-a3f21b9c`. The card number and a slug of the
  title say which card it belongs to; a short id on the end makes running the same card
  twice ordinary rather than a collision. The `run/` prefix keeps machine-made branches in
  their own namespace, so a person listing branches can tell which ones a human made.
- **The folder name is deliberately shorter than the branch name** — `28-a3f21b9c`. It
  becomes the prefix of every path inside the checked-out repository, and Windows still
  refuses paths beyond 260 characters unless the machine has been told otherwise. A build
  failing because of where we put the folder would be a miserable thing to debug, so the
  readable part lives in the branch name, where nothing is nested underneath it.

**What "released" means, exactly:** the directory is gone and git holds no record of it,
whether or not the agent left uncommitted changes behind — refusing to remove a dirty copy
would strand it forever, which is the one outcome this has to prevent. A branch with a
commit on it survives, because a commit is evidence even when the run failed. A branch
still sitting exactly where it started records nothing and goes with the directory.

**The failure nobody plans for:** a folder deleted by hand, or lost to a crash, leaves git
still believing a working copy is there. Every request clears those first, so old wreckage
cannot break a new run.

### 4. The task brief

**What it owns:** turning a card into instructions an agent can act on.

A card as the board holds it is a title, a number and some labels. An agent needs the
issue body, and usually its comments — which the current board query does not fetch,
because drawing a card never needed them. So this needs a small second reader for issue
detail.

**Forces a decision:** how much of the target repository's conventions to inject. This is
the module that most determines whether the results are any good, and also the one hardest
to get right before watching real runs. Start deliberately thin.

### 5. The agent runner

**What it owns:** launching Claude Code inside a workspace and surfacing what it does.

It runs the agent in streaming mode — the mode that emits structured events as it works,
rather than one blob at the end — and reads that output line by line.

**This is where the project's central rule becomes code.** "The agent edits files and
nothing else" is not a convention here; it is an argument passed at launch denying the
agent the ability to run git, the GitHub CLI, or docker. Every one of those actions is
performed by deterministic code elsewhere in this pipeline.

**Forces a decision:** the interface has to be shaped so a second agent — Codex is the
likely one, as a reviewer — can be dropped in without anything above it changing. That
means this runner must not leak one vendor's output format upward. See module 6.

**Verified on 2026-09-06 by a throwaway spike (issue #29).** These flags launched Claude
Code 2.1.263 inside a real workspace six times, and all six ran to completion without ever
hanging. The model and effort pair was added on the sixth run, once the default below was
chosen:

```
claude -p
  --output-format stream-json --verbose
  --permission-mode bypassPermissions
  --permission-prompts none
  --model sonnet --effort xhigh
  --disallowedTools "Bash(git *)" "Bash(gh *)" "Bash(docker *)" AskUserQuestion
```

The prompt goes in on standard input, which is then closed. Nothing has to be quoted, and
closing the stream is what makes "nothing will ever be typed at it" a fact rather than a
hope.

**`--permission-prompts none` is the agent-side half of the rule the git runner already
enforces:** anything that would stop and ask a person is refused instead of waited on.

**What that costs, named 2026-09-07.** Three different things get called "the agent needs
input", and only one of them is a gap. Asking permission for a forbidden action is refused
on purpose, and arrives as its own event. Needing a credential is already settled: this tool
never handles a typed secret, it relies on the machine's existing credential helper. But
**an agent that does not understand the card cannot ask either**, because `AskUserQuestion`
is in the disallowed list — so ambiguity does not stall a run, it produces confident wrong
work that is only caught at review.

That is the right trade for an unattended MVP, where a run hanging overnight is worse than a
run guessing. It is the wrong trade for anything watched.

**The eventual answer is a third run state, *waiting on you*:** the card shows the question,
and the answer is typed into it. This needs no terminal, because the stream is two-way —
`--input-format stream-json`, which the CLI's own help describes as *realtime streaming
input*, works alongside the `-p` mode used here. `ADR-001` rule 9 reserves
`Outcome: needs-input` for the commit such a step would write.

**Not built and not scheduled.** Build it when a real run fails because it could not ask;
right now that failure is predicted, not observed.

**The central rule holds, and was checked rather than assumed.** Told to run
`git status --short`, the agent was refused before the command reached a shell, and
reported it plainly: *"Permission to use Bash with command git status --short has been
denied."*

**The spike found something nobody had thought about: the launched agent inherits the host
machine's own Claude Code configuration** — output style, thinking setting, plugins,
skills, effort level. On the machine this ran on that meant 77 tools and 57 skills loaded
into a run that needed neither. Clearing the inherited environment variables changed
nothing, because the inheritance comes from a settings file on disk, not from the
environment. Asking the CLI to ignore it did work: with
`--disable-slash-commands --strict-mcp-config --settings <json>`, 77 tools became 28 and
57 skills became 0.

**So a run is only reproducible if this module states the agent's configuration rather
than accepting whatever the machine happened to have.** That is the git runner's
controlled-environment argument again, one level up.

**The default is Sonnet at `xhigh` effort** — `--model sonnet --effort xhigh` — decided
2026-09-06, and measured rather than assumed. Every earlier spike run had silently used
Opus, inherited from the machine along with everything else above. Given the identical task,
Sonnet finished in 13.0s against Opus's 14.1s, produced an equally legible stream, and
metered at less than half the price while consuming *more* tokens: what differs is the
price per token, not the amount of work done. Stating the model is part of stating the
configuration — a runner that accepts whatever model the machine prefers is not
reproducible either.

**What a run costs is not what a run spends.** The figure Claude Code reports when it
finishes — `total_cost_usd`, $0.20 for that Sonnet run and $0.38 for the Opus one — is what
those tokens *would* cost at pay-as-you-go prices. On a subscription nothing is billed, so
it is a size measurement wearing a currency symbol, useful for comparing two runs and
useless as an invoice.

**What is really spent is allowance, and every run says how much is left.** A
`rate_limit_event` arrives several times during a run carrying two windows, five-hour and
seven-day, each as the fraction already used. Five trivial runs moved the five-hour window
from 0.28 to 0.31 and did not visibly move the seven-day one. On this account overage is
refused rather than billed — `"overageStatus":"rejected"` — so **exhausting the allowance
stops runs; it does not start spending money.** Whether Sonnet also spends less allowance
than Opus could not be shown here: the reading is only precise to one percent and a single
run moves it by about that much.

**So "out of allowance" is a run outcome this module has to name**, alongside finished and
failed. A run that stopped because the window was full failed for a reason that has nothing
to do with the card it was sent to do, and saying so is the difference between a useful
board and a confusing one. Because the remaining fraction arrives *during* every run, the
coordinator can see it coming instead of discovering it as a crash. The reference
implementation, vibe-kanban, parses this same event and then discards it; it tracks how full
the context window is getting instead, and never looks at cost at all.


### 6. A normalised event vocabulary

**What it owns:** the difference between "what Claude Code printed" and "what a run did".

Claude Code emits its own JSON shapes. If those go straight to the browser, the front end
is welded to one vendor's format and a second agent could never be added without rewriting
the page. So the agent runner translates into a small vocabulary of its own: *run
started*, *agent said something*, *agent used a tool*, *tool returned*, *error*, *run
finished*.

A small module, easy to skip, expensive to add later.

**What the events actually are, observed on 2026-09-06 across five runs.** Nine kinds
appeared:

| Kind | What it is |
| --- | --- |
| `system` / `init` | the run starting: model, permission mode, tool and skill counts, session id |
| `assistant` | the agent speaking, thinking, or calling a tool |
| `user` | a tool returning, including a refusal marked `is_error` |
| `result` / `success` | the run ending: turns, duration, cost, closing answer |
| `stream_event` | token-by-token pieces, only when partial messages are asked for |
| `system` / `permission_denied` | a tool call refused, with the reason already in a sentence |
| `system` / `status`, `system` / `thinking_tokens` | housekeeping, nothing worth showing |
| `rate_limit_event` | how much quota is left |

The sketched vocabulary above survives, with two corrections.

**A refusal is not an error.** It is the expected outcome of this project's central rule,
and dressing it as a failure would be wrong. It needs a verb of its own.

**"Agent used a tool" has to carry the command, not just the tool name — and the reason it
matters is now settled: the habit depends on the model.** Opus read and wrote files through
the shell — `cat README.md`, `cat > SPIKE_NOTES.md` — in all five of the first runs. Sonnet,
given the identical task, used the file-reading and file-writing tools instead. So "used
Bash" says nothing; "used Bash (cat > SPIKE_NOTES.md)" is legible, and the view has to read
well for both habits without being built around either.

The consequence is larger than the wording: **what a run changed cannot be relied on from
the events, because it depends which model ran.** Only the working copy knows for certain,
which is what `ADR-001-step-commits.md` already assumes when it makes the commit the
handoff.


### 7. The run record

**What it owns:** what happened — which agent ran, against which card, when, in which
workspace, on what branch, with what outcome and which pull request.

**This is execution history, and emphatically not task state.** GitHub owns task state.
Nothing here is allowed to become a second copy of the board.

~~**Deliberately in memory to begin with.**~~ **Superseded 2026-09-11 —
`ADR-002-remembering-runs.md`.** The rule was: hold runs in memory, watch what they actually
produce, then persist the shape that turned out to matter, because the cost of being wrong is
losing run history on restart and at that stage it was not a cost. Both halves have now
happened — runs have produced a shape worth storing, and a restart turned out to cost
something after all. This module gets a local store. What it holds is named in the decision
record; ~~building it is issue #55~~ **built 2026-09-16 as #68, #69 and #70**.

**Narrowed by `ADR-001-step-commits.md`.** Because every step of a run ends in a git
commit, the run's own branch already holds its step history — what ran, in what order,
what each changed, which failed. What is left for this module is only what lives outside
any single branch: that a run exists at all, and where to find it.

**Observed 2026-09-07, on the first real runs.** Losing run history on restart costs slightly
more than this predicted. A run holds the only handle to its working copy, so a restart strands
the folder — three test runs left three checked-out copies on disk with nothing left that knew
how to release them, and they had to be removed by hand. That does not change the decision. It
names the second thing a minimum record outside the branch has to hold, alongside the point in
`ADR-001`'s addendum that a failed `prepare` has no branch to be recorded in.

### 8. Fan-out to watchers

**What it owns:** letting several browser tabs watch one run, including a tab that opens
halfway through.

A late joiner must get the backlog and then the live tail, and one slow reader must not
stall the writer. A bounded queue per watcher, with a stated policy for what happens when
one fills up.

**Sized on 2026-09-06.** A fourteen-second run produced 42 KB across sixteen events, and
two of those events were 13 KB and 12 KB on their own, because a tool result carries
whatever the tool printed. A run of any real length will produce megabytes.

So the queue has to be bounded in bytes rather than in events, and a large tool result
needs truncating before it reaches a browser.

**Built 2026-09-11 in #61, and two details came out differently.** The *backlog* is bounded by
estimated bytes as this predicted, at roughly 4 MB per run, sized against the measurement above.
Each *watcher's own queue* is bounded by event count rather than bytes, because it holds
references to events the backlog already owns rather than copies of them, so its cost is the
count and not the size. Truncation of a long tool result happens earlier than this expected —
module 6's reader already shortens every field before an event reaches the hub — and there is no
log keeping the full text, because there is no log at all. The stated full-queue policy is: a
slow watcher is disconnected, never blocked and never silently starved. A disconnected watcher
reconnects by itself and re-reads the backlog, so falling behind costs a reconnect; silently
skipping events would leave a transcript with an invisible hole in it.

Turning partial messages on roughly triples the event count — a ten-second run produced 40
events rather than 11 — and that is the difference between a screen that updates and one
that looks frozen. The longest silence in a run without them was 8.1 seconds, while the
agent composed its closing answer. With them it was 1.2.


### 9. The run endpoints

**What it owns:** the HTTP surface — start a run, list runs, read one run, subscribe to a
run's events.

**Forces a decision: how the live stream reaches the browser.** Recommendation:
**server-sent events** rather than websockets. The traffic is one-way, text, and
long-lived; server-sent events reconnect by themselves, need no extra library, and pass
through the development proxy unchanged. Websockets buy two-way messaging this does not
need and cost real complexity. If a later feature genuinely needs to talk back — cancel a
run, answer an agent's question — that is an ordinary request, not a reason to change
transport.

### 10. The run coordinator

**What it owns:** sequencing everything above, and surviving.

A run is a small state machine: queued, preparing a workspace, running, landing, then done
or failed. Something has to drive it, cap how many go at once, and — importantly — keep it
alive after the HTTP request that started it has returned. That means a background service
in the host, not work done inside a controller action.

**Forces a decision:** how many runs may go at once. Recommendation: one, configurable.
Concurrency is where this gets genuinely hard, and it is not what the MVP is testing.

### 11. Landing the result

**What it owns:** turning a finished run into a pull request — stage, commit with a
generated message, push the branch, open the pull request linked to the issue.

Every step is code we wrote. The agent is never asked whether to commit, what to branch
from, or when to open a pull request.

**Guards that matter more than they look:** a run that changed no files must not open an
empty pull request, and a run that failed must not open one at all.

**The commit message has a defined shape**, set by `ADR-001-step-commits.md`: a human
subject and body, then structured `Key: value` trailers that git can query directly. Build
them with `git interpret-trailers` rather than string concatenation — git only recognises
a trailer block if every line of the last paragraph parses.

### 12. Writing the card back

**What it owns:** moving the card to "In review" when the pull request opens.

This is the first thing in the whole tool that **mutates GitHub**, and it needs one
concrete change to code that already exists. The board query currently fetches the *names*
of the Status column's options, which is all that drawing needs. Moving a card needs the
field's identifier and the chosen option's identifier as well. A small change, easy to
miss, and it blocks the last capability.

### 13. The two boards in the browser

**What it owns:** a second board — the run board — beside the GitHub one, a "run" action on
a card, and a badge on a GitHub card saying a run is in progress.

**Decided 2026-09-07: there are two boards, and they are deliberately not merged.** The
GitHub project board and the run board are separate views. The run board may arrive as a
panel that slides in over the GitHub one rather than as a route of its own; that is a layout
choice and can change without touching anything else.

They stay separate because their columns are different kinds of word. GitHub's Backlog,
Ready, In progress, In review and Done are **decisions a person made**. The run board's
columns are the five steps of `ADR-001` — prepare, understand, change, check, land — which
are **facts about a process**. Forcing either into the other is what would produce the
second board that needs reconciling, which capability 1 of `MVP.md` exists to avoid.

**Since 2026-09-14** (`ADR-004-steps-are-an-editable-list.md`) a run's steps are a list a
person edits, chosen from fixed *kinds*, and the columns below are those kinds rather than
five names. Everything else in this section holds: a run still copies its list the moment it
starts, so every step is still drawn before it runs.

**The run board's columns are those five steps, and its cards are runs.** A run enters at
prepare and moves right. Several runs are visible at once, each sitting at the step it has
reached — which a single-run log view structurally cannot show, because it has no concept
of more than one run.

**Every step is drawn before it runs.** This is the point of the module. A view showing only
what has already happened leaves the shape of the run in the user's head, and that is the
part Azure DevOps and GitHub Actions already do better than any log. Because the five steps
exist before the run starts, all five are on screen from the first second, with the
unreached ones visibly not started.

**Each step says who performed it.** Prepare and land are the tool's own git and GitHub
calls; understand, change and check are the agent. Those other tools have nothing to
distinguish here, because everything in them is a script somebody wrote. Here it is the
trust question, and it costs nothing to show — the addendum to `ADR-001` puts the boundary
exactly on step edges.

**A step opens into what actually happened** — the agent's reasoning and the files it
touched, rather than a shell transcript. That is the second thing those tools cannot do:
they replay commands from a file, this replays decisions.

**The test any version of this screen has to pass.** If the picture says nothing the log
does not, it is decoration, and what has been built is a worse Actions. The question to ask:
can you glance at a run and know **where it is** and **whether to worry**, without reading a
line of output? If not, the screen is wrong — not the person looking at it.

Visual design and customisation are explicitly later. The first version is for the people
building this.

The application already routes, and its routing comment already anticipates this screen, so
this is new pages rather than a restructuring.

### 14. Configuration

**What it owns:** where workspaces live, which agent binary and model, how many runs at
once, and whether landing pushes automatically or waits.

Two of those now have decided defaults rather than open questions: workspaces live outside
the source tree under local application data (module 3), and the agent runs as Sonnet at
`xhigh` effort with the host machine's own Claude settings switched off (module 5). Both
are settings and not constants — the point is that the tool states them rather than
inheriting whatever the machine happened to have.

## What to build first

The recommended order, with the reasoning, because the ordering is the useful part:

1. **The git runner and workspace provisioning** (modules 2 and 3). No agent involved, so
   it can be checked by hand — ask for a workspace, look at the directory, confirm the
   branch. It is also a prerequisite for everything else.
2. **The streaming process runner and the agent runner** (modules 1 and 5). Do this early,
   not late: it is the largest unknown in the plan, and everything downstream assumes it
   works. If streamed agent output turns out to be unusable, that changes the design, and
   it is far cheaper to learn now.
3. **Event vocabulary, run record, fan-out, coordinator, endpoints** (6 through 10). This
   is where a run becomes a thing with a life of its own rather than a function call.
4. **The run view** (13). The first moment the tool is watchable, which is the entire point
   of the first part of the premise.
5. **Landing and board write-back** (11 and 12). Last because they are the least uncertain
   — deterministic git and GitHub calls — and because there is nothing to land until the
   rest works.

Step 2 is the one worth doing as a throwaway spike first. Everything else is ordinary
construction; that one is a question.

## Deliberately not here

- ~~**A database.**~~ **No longer out, 2026-09-11** — `ADR-002-remembering-runs.md`. Module
  7 said watch a real run first; real runs have now been watched.
- **Webhooks.** Polling is phase one by decision. Webhooks change the trigger, not the
  design.
- **A workflow engine.** Rejected outright — GitHub already runs the durable state
  machine. See `VISION.md`.
- **More than one agent.** The interfaces are shaped so a second can arrive; nothing is
  built for it yet.
- **Verification gates, and drawing what changed.** Parts two and three of the premise.
  See `VISION.md`.

## What would tell us this sketch is wrong

Worth writing down now, while changing course is still cheap:

- Streamed agent output turns out too coarse to be worth watching — then the live view is
  a log tail, and capability 3 is smaller than it looks.
- Worktrees fight with real repositories' tooling — then workspaces become full clones and
  everything else stands.
- The task brief matters far more than the plumbing — then module 4 deserves the attention
  this sketch gives to modules 1 through 3.
