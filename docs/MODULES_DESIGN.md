# Modules — the pieces the MVP still needs

Sketched 2026-09-06. This is a **rough shape, not a contract.** It exists so the remaining
work has names and seams before anyone starts typing, and so the order of building is a
decision rather than an accident. Expect it to be wrong in detail; the first real agent
run is what corrects it.

Read `MVP.md` first — it says what "finished" means. This says what has to be built to get
there.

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
sitting on it, and workspace provisioning sitting on that. Everything else here is still
new. Nothing in the repository launches an agent, keeps a record of a run, or writes
anything back to GitHub.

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

The left column is capabilities 2 and 4 in `MVP.md`; the branch to the right is
capability 3.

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

### 6. A normalised event vocabulary

**What it owns:** the difference between "what Claude Code printed" and "what a run did".

Claude Code emits its own JSON shapes. If those go straight to the browser, the front end
is welded to one vendor's format and a second agent could never be added without rewriting
the page. So the agent runner translates into a small vocabulary of its own: *run
started*, *agent said something*, *agent used a tool*, *tool returned*, *error*, *run
finished*.

A small module, easy to skip, expensive to add later.

### 7. The run record

**What it owns:** what happened — which agent ran, against which card, when, in which
workspace, on what branch, with what outcome and which pull request.

**This is execution history, and emphatically not task state.** GitHub owns task state.
Nothing here is allowed to become a second copy of the board.

**Deliberately in memory to begin with.** `MVP.md` argues that guessing a database schema
before watching one real run is exactly the pre-design this project moved away from. Hold
runs in memory, watch what they actually produce, then persist the shape that turned out
to matter. The cost of being wrong is losing run history on restart, which at this stage
is not a cost.

**Narrowed by `ADR-001-step-commits.md`.** Because every step of a run ends in a git
commit, the run's own branch already holds its step history — what ran, in what order,
what each changed, which failed. What is left for this module is only what lives outside
any single branch: that a run exists at all, and where to find it.

### 8. Fan-out to watchers

**What it owns:** letting several browser tabs watch one run, including a tab that opens
halfway through.

A late joiner must get the backlog and then the live tail, and one slow reader must not
stall the writer. A bounded queue per watcher, with a stated policy for what happens when
one fills up.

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

### 13. The run view in the browser

**What it owns:** a "run" action on a card, a screen showing a live transcript, and a
badge on the card saying a run is in progress.

The application already routes, and its routing comment already anticipates this screen,
so this is a new page rather than a restructuring.

### 14. Configuration

**What it owns:** where workspaces live, which agent binary and model, how many runs at
once, and whether landing pushes automatically or waits.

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

- **A database.** Module 7 says why: watch a real run first.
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
