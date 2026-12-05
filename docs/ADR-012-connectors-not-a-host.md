# ADR-012 — The tool is connectors and setup, run by each person on their own machine

Decided 2026-10-09 by the owner, in a conversation about sharing the work once a second person
joined the team, and revised the same day with the owner's answers to the first draft. §1 and §5
gained where a person's own settings are kept on 2026-10-10. Status:
**accepted: §1 to §7. Open: the questions listed at the bottom.** The cards are named under *What it changes in the cards*.
*(Amended 2026-10-22: an addendum of that date, at the end, adds several projects on one computer, a
person's own settings over the team's, and a run seen from other computers while it is under way.)*

This record **reverses**:

- `VISION.md`, *Who this is for, and how big it gets* (2026-09-08), and *What this is not*, its
  bullet *Not a product*: the tool is now for a team and for other people who set it up
  themselves. "Other people would want this" is an argument again, within the limits of §1;
- `CLAUDE.md`, *It is a personal instrument for one person and one machine*.

It **narrows**:

- `VISION.md`, *One computer, one person, one running copy of the tool* (2026-09-14), already
  narrowed by ADR-011: there are now several people and several computers. **Each run still has
  one writer, the computer that ran it** (ADR-011), and each computer runs its own copy of the
  tool. What is shared is shared through the forge (§3);
- `VISION.md`, *Breadth is never a reason to build*: a second forge or a third agent may now be
  built because somebody using the tool needs it, but only as a connector (§2), never as a change
  to what a run is;
- *(added 2026-10-12, each marked where it stands)* `ADR-004-steps-are-an-editable-list.md` §5,
  `RUN_STORE_DESIGN.md` §10, §11 and §12's table of what survives a restart, and `ADR-006`'s card
  list,
  which put a workflow in a database table: it is a profile's file (§5); and
  `ADR-003-steps-pushed-and-runs-resumed.md`, *The boundary: one computer, one person, one
  instance*, as `VISION.md`'s section of that name above.
- *(added 2026-10-13, each marked where it stands)* `ADR-011-a-runs-lasting-record-is-its-pull-request.md`'s
  "the tool is now internal", §1's "The tool is internal. Git-based hosts come next" and the cost
  it accepts "for this internal, private repository": each person runs their own copy (§1), and
  another forge is only a connector (§2).

It **keeps**:

- the agent edits files and nothing else; git and the forge are deterministic code (`CLAUDE.md`,
  Rules);
- a run neither inherits a person's own agent setup nor leaves anything in it (ADR-010). That rule
  is what makes a connector safe to hand to somebody else;
- the forge owns the work and this tool owns the running of it: the board is a projection, never
  a copy (`VISION.md`, part one);
- a run's lasting record is its pull request (ADR-011).

## The problem

- **The team is now two people on more than one computer.** Both run agents against the same board
  (KnowledgeNetworkOrg project #5). Nothing stops both computers from starting a run on the same
  card, and each computer keeps its own board settings in `%LOCALAPPDATA%`, so the two can drift.
- **The scope rule forbids the obvious next steps.** `VISION.md` rules out accounts, multi-user
  anything and any second machine. Every design conversation about sharing work has to argue
  against it first.
- **Owning more costs more to keep.** Accounts, a server, a shared database or our own view of
  every agent's insides would each be a system to run, secure and keep in step with upstream
  changes. A team of two can't keep that up, and none of it is what makes the tool worth using.
- **How a run goes is fixed in code or kept per computer.** The writer is hardcoded in
  `useHeldStart.ts`, and the two computers can't agree on a workflow, model or flags.

## The decision

### 1. The tool runs locally and owns no accounts, no server and no shared store

- **Each person runs their own copy of the tool on their own computer.** Nobody hosts it for
  anybody else.
- **The tool never authenticates anyone.** Who a person is comes from the forge's own sign-in on
  their computer (today the `gh` login), and an agent's access comes from that agent's own sign-in
  (Claude Code's, opencode's). The tool never asks for, stores or passes on a password, token or
  key. #131 already states this for forges; it now holds for everything.
- **There is no server and no shared database.** The runs database stays local working memory
  (ADR-011 §1). Anything another person needs to see goes through the forge (§3).
- **A person controls where their data is** (owner, 2026-10-10). The tool keeps no copy of
  anybody's data anywhere of its own. Work lives on the person's computer and on their forge; a
  person's own settings live on their computer or in a private repository they own (§5); what an
  agent sees goes to the provider the person chose for it, under that provider's terms. That is
  the promise the tool is described by, and it holds only while this section does.

Why: what the tool is worth is the workflow it runs (its steps, the review loop and the board it
draws), not the plumbing under it. Everything left out here is something the forge or the agent
provider already does better, and keeps up to date at their own cost.

### 2. One connector for each agent provider and one for each forge

The outside world is reached through two independent kinds of connector.

- **An agent connector** starts a provider's coding agent on one step and reports how it ended.
  `IAgentHarness` is that seam today, with Claude Code and opencode behind it.
- **A forge connector** reads the board and the card, moves the card, and opens and merges the
  pull request. #131 puts that seam in place. GitHub is the only one built; GitLab and Azure DevOps
  are added behind it when somebody using the tool needs them, not before.

**A connector depends on as little of its tool as it can.** That keeps an upstream release from
breaking us:

- **An agent connector uses only** how to start the agent with a prompt, a model and an effort;
  how to tell when it has finished and whether it succeeded; and what it reports spending (ADR-011
  §6). What it did is read from the working copy, with git, never from the agent's own account of
  it. The tool's decisions come from buttons the agent presses (ADR-010), never from parsing its
  output.
  *(Narrowed 2026-12-05 by ADR-016 §5: an agent connector has a second use, holding a
  conversation for the tool's own chat.)*
- **A connector's live output is shown, not translated.** The board may show an agent's transcript
  as the agent writes it, but nothing in the tool decides anything from it, and the tool keeps no
  common vocabulary for every agent's tool calls and thinking. A change to an agent's output
  format can then break a view, never a run.
  *(Narrowed 2026-12-05 by ADR-016 §5: for the chat, the tool reads the reply text, the sign that
  it has ended, the spending and the session's name out of the output. Still no tool calls, no
  thinking, and nothing decided from the reply.)*
- **Each connector has a contract test** that runs against the tool's installed version and checks
  exactly the surface above. The versions a connector is known to work with are written down
  beside it. An upstream change then shows up as one failing test, not as a run that breaks on
  somebody's computer.
- **The two kinds never depend on each other.** Adding an agent doesn't touch a forge connector,
  and the reverse. N agents and M forges cost N + M connectors, not N × M.

### 3. The forge is the shared layer

What two people, or two computers, have to agree on lives on the forge, in places it already
offers:

| What | Where |
| --- | --- |
| who a person is, and who is on the team | the forge's sign-in and its organisation's members |
| the work, and which column it is in | the forge's board (the board is a projection, never a copy) |
| who is running a card | the card's assignee (§4) |
| a run's result and its lasting record | its pull request and pull ref (ADR-011) |
| a review a person gives | the pull request's review and comments |
*(Narrowed 2026-10-22 by the addendum of that date: a run under way is also read from its draft pull
request, by every computer.)*

Nothing in this list needs a store of our own. The forge already enforces the permissions on it,
keeps its history and lets every computer read it.

### 4. A run claims its card by assigning it to the person who started it

- When a run starts, the tool assigns the card's issue to the person whose forge login started it,
  before the agent starts. The claim is the issue's own assignee, not a field of our own on the
  board (owner 2026-10-09).
- A card assigned to somebody else is drawn as theirs, and its Run button asks before it starts. It
  does not silently refuse: on a team of two, an override is worth one question.
- **The claim is not released when the run ends.** The person still owns the card until its pull
  request merges or is closed, and the forge's own assignee field already reads that way.
- This is a convention, not a lock. Two computers that start within the same second can both claim
  a card. On a team this size that is accepted; #289's one-run-per-card rule still holds on each
  computer.

### 5. Settings copy Claude Code's layout, with a settings page that switches profiles

Revised by the owner on 2026-10-09: we copy how Claude Code lays out `.claude/` instead of
designing our own, under the repository's `.kncode/` folder, and the settings page switches
between profiles on top of those files. `.kncode/` already holds each run's record under `runs/`
(ADR-007, ADR-011); settings and profiles sit beside it, and the tool never reads settings from
`runs/`.

- **Three settings files, merged**, as the three levels of Claude Code's settings that apply to one
  person are:

  | File | Claude Code's | Wins | The tool writes there |
  |---|---|---|---|
  | `.kncode/settings.local.json`, personal, not committed | `.claude/settings.local.json` | 1st | the active profile; the models this person offers per agent (#345) |
  | `.kncode/settings.json`, shared, committed | `.claude/settings.json` | 2nd | nothing: the board, the status mapping and the default profile are edited by pull request |
  | `~/.kncode/settings.json`, this person on this computer | `~/.claude/settings.json` | 3rd | how many runs at once, the silence lengths |

  The shipped `appsettings.json` and the code's defaults sit below all three. Sections merge key by
  key and a value replaces the one below it; a blank value doesn't unset one. `%LOCALAPPDATA%` stops
  holding the settings file; the run workspaces and logs stay there.
  *(Narrowed 2026-10-22 by the addendum of that date: the personal file also holds the person's
  overrides of how a run goes. This computer's name, its home repositories and how many runs at once
  move to a fourth file, `~/.kncode/computer.json`, which is never moved to a private settings
  repository.)*
- **The board is the team's and can't be overridden.** The board and the status mapping are read
  only from `.kncode/settings.json`. A value for them in either other file has no effect, and the
  settings page shows it as ignored, with the file it sits in. The page shows the board read-only;
  a new team sets it by editing the shared file and committing it.
- **The board comes from one home repository; a profile comes from the card's repository**
  (owner, 2026-10-09). The board can hold cards from several repositories, and it has to be known
  before any card is picked, so the settings files and the board are read from the home
  repository: a checkout on this computer that the person names in `~/.kncode/settings.json`, the
  tool's own clone if they name none. A profile is about how one repository is built and checked,
  so it belongs with that repository, as `.claude/` does: a run looks for the active profile's
  name in the card's repository first, then in the home repository, then falls back to the
  shipped default profile.
  *(Narrowed 2026-10-22 by the addendum of that date: a computer serves several projects, each a
  home repository of its own, listed in `~/.kncode/computer.json`.)*
- **Files are read from checkouts on this computer**, as Claude Code reads `.claude/`. The home
  repository is read as checked out, edits not yet committed included, and a change reaches the
  other computer once that computer has pulled. The card's repository is read from the copy the
  run works in, at the commit the run starts from. A home repository with no
  `.kncode/settings.json` runs on the shipped defaults.
  *(Narrowed 2026-10-22 by the addendum of that date: profiles are read through the forge when the
  run starts, at the head of each repository's default branch, before any working copy exists. A
  profile edit in a checkout counts once it is merged.)*
  *(Changed 2026-10-24 by the addendum of that date, the owner's decision: a project's shared file
  is read from its repository on GitHub, at the branch each computer picks for it (its default
  branch unless picked), with the last copy kept for when GitHub cannot be reached. A project with
  no GitHub remote is still read from its checkout, and the personal file is still read from the
  checkout.)*
- **Which agents run, with what, and which steps, is a profile**, the way Claude Code keeps
  `CLAUDE.md` and `agents/` beside its settings. A profile is a folder,
  `.kncode/profiles/<name>/`, holding `profile.json` (which provider writes and which reviews, with
  the model and effort for each, and the extra flags each agent starts with), `workflow.json` (the
  steps, once #77 builds it) and `context.md` (the starting Markdown given to the agent at the start
  of each step). A profile's model and effort win over the shipped `Agent:Model` and `Agent:Effort`.
- **At the start, profiles are a preconfigured set, switched but not edited from the tool.** They
  are committed and changed by pull request; the tool ships a default profile for a repository that
  has none. A profile's flags and Markdown run on every computer that pulls them, so a change to
  one is reviewed like code. Personal profiles, edited from the tool, come later, once a fixed set
  proves too stiff.
  *(Narrowed 2026-10-22 by the addendum of that date: how a run goes, each role's pick, the level
  and the loop limits, can be set from the tool, as a person's own or, through a pull request the
  tool opens, as the team's default.)*
  *(Changed 2026-12-05 by the addendum of that date: personal profiles are built now. A person keeps
  named profiles of their own on this computer, edited from the tool, and marks one as their
  default. The per-value override and the team-default pull request are withdrawn.)*
- **The settings page switches profiles.** The active profile is the one named in the personal
  file, else the shared file's default, else the shipped default profile; both files are the home
  repository's. If the named profile is
  gone after a pull, the tool uses the next one down and says so on the page. The page writes only
  the personal file and the user file, never the shared file or a profile, and shows each value
  with the file it came from. The header shows the active profile and switches it too.
  *(Narrowed 2026-10-22 by the addendum of that date: the page may open a pull request that changes
  a profile, from a working copy of the tool's own. It never commits to a default branch.)*
- **Settings merge; a profile doesn't.** A profile is used whole, never mixed with another: a value
  it leaves out falls back to the shipped default profile. That keeps "which profile ran this" a
  complete answer.
  *(Narrowed 2026-10-22 by the addendum of that date: a person's override sits on top of the
  profile, and a run records each value with where it came from.)*
  *(Changed 2026-12-05 by the addendum of that date: the override is withdrawn. A person's own
  profile is used whole, as a team profile is.)*
- **A run reads the files when it starts and copies the active profile**, its workflow and its
  Markdown included. It records the profile's name and the commit it was read at with its steps, so
  its pull request says which one ran (ADR-011). A change to the files, or a switch, changes the
  next run, never one already running. A run that edits `.kncode/profiles/` in the card's
  repository changes the profile only through its pull request.
- **A profile can't loosen what a connector depends on.** It is the tool's own setting, handed to
  the agent explicitly; the tool still never reads the person's own agent setup (ADR-010). The
  flags a connector sets to keep a run isolated and to read its outcome (§2) always win over a
  profile's extra flags.
- **The personal file is kept out of git without touching a committed file.** The tool adds
  `.kncode/settings.local.json` to `.git/info/exclude` if it is missing there.
- **A person's own settings stay on this computer or go to a private repository they own**
  (owner, 2026-10-10). The person chooses, and can change the choice later:
  - **local**, the default: the personal file and the user file live only on this computer, as
    above;
  - **their own private repository**, on whichever forge they use (GitHub today; another once its
    connector exists, §2). The tool creates it in the person's own account through the forge
    connector, keeps a checkout of it under `~/.kncode/`, pulls it at start and commits and pushes
    each change the settings page makes, so every computer the person uses reads the same. Only
    that person, and the forge hosting it, can read it.
    *(Narrowed 2026-10-22 by the addendum of that date: what describes this computer, its name, its
    checkouts and how many runs at once, is kept in `~/.kncode/computer.json`, which never moves
    here.)*

  The choice moves where the two files are kept, not their place in the merge. Nothing secret is
  ever written there: sign-ins, tokens and keys stay on each computer with each agent and forge
  (§1). Switching copies the files across and deletes nothing; the person removes the old copy if
  they want it gone.
- **Moving off `%LOCALAPPDATA%` happens once, on first start.** The runs-at-once and silence values
  are copied to `~/.kncode/settings.json`. The board and status mapping are shown on the page, for
  the person to commit into `.kncode/settings.json`. The old file is then left alone.
  *(Narrowed 2026-10-22 by the addendum of that date: the runs-at-once value goes to
  `~/.kncode/computer.json`, and each board, with its mapping, is shown for its own home repository.
  The level and loop limits become the person's override where they differ from the shipped
  defaults.)*

There is no profile service. Profiles are files in the repository and travel with it.

### 6. Diagnostics stay with the provider that owns them

Accepted by the owner on 2026-10-09 as the angle to try first. If a provider's own reporting turns
out too thin to judge a run by, that is a reason to revisit this section, not to quietly build our
own.

- **The tool does not build diagnostics for an agent's insides.** How a session spent its tokens,
  which tools it called and why it was slow are the agent's to report. Where a provider offers a
  page for a session (opencode's shared sessions, for example), the step links to it.
- **The tool keeps what is its own:** the run's steps, their outcomes, the cost each step reports
  (ADR-011 §6) and the transcript while the run is open. Where a provider has no page, as with a
  Claude Code session run locally, the local transcript is the fallback, as it is today.
- #182 (where a step's time went) is reread under this rule before it is built: whatever it needs
  from inside the agent's session, the provider has to report.

### 7. A local model is reached through a harness, never directly

Decided by the owner on 2026-10-09. The local-model destination (`VISION.md`, 2026-09-11) stands,
and it is reached the same way as every other model: through a coding-agent harness that runs on
the person's computer and talks to the local model. opencode with a local provider is the first
candidate; another harness is one more agent connector (§2).

- **The tool never calls a model's API itself.** Calling a model directly would make the tool
  responsible for everything a harness does: the tool-calling loop, file edits, the shell, context
  management, retries. That is a second agent built inside the tool, and it contradicts §2's thin
  connector.
- **Whether a local model is good enough is the harness's and the model's problem.** The tool runs
  the same steps and the same review loop on it, so a local writer can be checked by a hosted
  reviewer, or the reverse.

## What it costs, honestly

- **Upstream changes still break things, only in smaller places.** A connector that depends on a
  flag the provider renames stops working until it is fixed. The contract tests make that quick to
  see, not impossible. Providers change their command-line tools often, and keeping up is a
  standing cost of every connector we keep.
- **A forge connector costs more than an agent connector.** Pull requests look much the same on
  GitHub, GitLab and Azure DevOps; boards don't (a project field, labels, a work item's states).
  ADR-011's pull ref doesn't carry over unchanged either: GitLab deletes a merge request's ref 14
  days after it closes.
- **Providers and forges are moving into the same space.** Agent providers ship their own forge
  integrations, and forges ship their own agents. A thin connector layer is easy for either to
  copy. What they have no reason to copy is a workflow that crosses vendors, such as one vendor's
  agent writing and another's reviewing, and a local tool with no service of ours to trust. That
  is the position this record takes, and the reason §1 is kept strict.
- **Claiming by assignee is a convention.** A person can reassign the card on the forge, and the
  tool goes by what the forge says.
- **No server means no live picture across computers.** One person's board shows another person's
  runs only as the forge sees them: the card's column, its assignee and its draft pull request.
  The steps of a run on another computer appear once its pull request carries them (#302).
  *(Narrowed 2026-10-22 by the addendum of that date: a run under way on another computer is drawn
  from its draft pull request, as of its last change of state.)*
- **Each provider's terms decide whether their sign-in may drive an unattended run.** The tool uses
  the person's own sign-in and never pools or shares one. Whether a subscription login, rather than
  an API key, may be used this way is checked per provider and written down beside its connector.

## What it changes in the cards

- **#341: a run claims its card by assigning it** (§4).
- **#342: settings move into `.kncode/`, laid out as Claude Code's `.claude/` is, and a run's
  workflow, agents, flags and starting Markdown become a preconfigured set of profiles that the
  settings page switches** (§5). The page stops editing the board.
- **#77** (the workflow table): a workflow belongs to a profile (§5), not to the board settings.
- **#343: each agent connector has a contract test** against the installed version, with its known
  versions written beside it (§2).
- **#122** (a person chooses the agent and model): the default writer and reviewer, with their
  model and effort, are part of a profile (§5). It replaces the hardcoded writer in
  `useHeldStart.ts` and the "the other agent reviews" rule.
- **#131** (a run names its provider): reread as the forge connector of §2. It stays not-for-now
  until somebody using the tool needs a second forge.
- **#114** (a page that sets up each coding agent): it is now the *setup* half of this record, the
  part another person meets first. It checks that each agent is installed and signed in, and it
  never signs them in itself (§1).
- **#182**: reread under §6 before it runs.
- **#358: a person's own settings are kept on their computer or in a private repository of their own** (§1, §5).
- **#359: a person switches between working as part of the team and on their own** (*Still open*); its details wait on the owner.
- **#345** (the models a person offers): the list is a personal setting, in `.kncode/settings.local.json` (§5).
- **`VISION.md` and `CLAUDE.md`**: the sentences this record reverses are marked, and `CLAUDE.md`'s
  description of the tool is changed in the same change as this record.

## Still open

- **Settings shared across several projects** (an organisation level above the project) come
  later, if needed.
  *(2026-10-22: not the several projects of the addendum of that date, which each keep their own
  settings. This is one set of settings above them.)*
- **Personal profiles** (§5): decided to come after the shared ones (owner, 2026-10-09), once
  the preconfigured set proves too stiff. Open: where they are kept and how they are edited; the
  person's private repository (§5) is the obvious place.
  *(Narrowed 2026-10-22 by the addendum of that date: a person's override of how a run goes is
  answered there. Whole personal profiles stay open.)*
  *(Answered 2026-12-05 by the addendum of that date: whole personal profiles, kept on this
  computer in the person's own file. Keeping them in a private repository stays with #358.)*
- **Switching between the team's setup and a personal one** (owner, 2026-10-10, #359): a person works either as part of the team (the team's home repository, its board and
  shared profiles) or on their own (their own setup), and switches between the two from the tool.
  Open: what "their own" holds (only profiles and settings, or a board of their own too) and
  where the switch lives.
- **How another person installs the tool.** Today it is a clone and `start.cmd`. A packaged release
  is a separate decision.
- **What, if anything, is paid for.** This record makes the tool something other people can run. It
  doesn't decide whether, or how, that becomes a business.
- **Which local harness comes first** (§7): opencode pointed at a local model, or a harness of its
  own. It is decided on the card that adds it, by trying it.

## Addendum, 2026-10-22 — several projects on one computer, a person's own settings over the team's, and a run seen from other computers while it is under way

Decided by the owner on 2026-10-22, when the settings cards were reworked. The picture is this.
One copy of the tool on a computer serves several projects, each with its own board. A run's
progress lives on the forge, in its branch and its draft pull request. Every computer that reads
the forge sees the run while it is under way, as well as after it ends.

What the owner decided is under *Decided*. What was worked out while writing this addendum is
under *Settled while writing it*, for the owner to correct when reviewing the change. The marks
this addendum leaves are in:

- this record: eight in §5, one in §3, one in *What it costs, honestly* and two in *Still open*;
- ADR-010's list of what the tool writes on this computer;
- ADR-011 §1 and *What it costs, honestly*;
- ADR-013 §3, §6 and its addendum of 2026-10-13 on loop limits;
- ADR-014 §1 and its list of what was settled.

`IMPLEMENTATION_ORDER.md`'s milestone 4 is rewritten in the same change.

**Words used here.**

- **A project:** one board, with the home repository that holds its settings.
- **The run block:** the hidden note at the end of a run's draft pull request description, which
  the tool writes and the board reads (ADR-011 §2, #302).
- **How a run goes:** each role's agent, model and effort, the review's strictness level (ADR-013
  §3), and the loop limits (ADR-013's addendum of 2026-10-13).

### Decided

1. **Settings are the foundation of milestone 4**, and are reworked for three things:
   - several projects served by one copy of the tool on one computer;
   - a run's progress kept on the forge, through its branch;
   - that progress seen from other computers' copies of the tool.
2. **Another computer reads a run still under way from its draft pull request's run block**, not by
   reading the run's branch directly.
3. **The settings cards are milestone 4's first stage, and milestone 4 comes before milestone 3**
   (the engine redesign).
4. **Working on one's own stays its own card** (#359), with its questions still open.
5. **How a run goes has a team default in the profile, and a person may override it for their own
   runs.** The settings page shows both and can set either. This covers the level and the loop
   limits as well as each role's pick (owner, confirmed 2026-10-22). It narrows ADR-013's addendum
   of 2026-10-13, which made the loop limits the person's setting: they still are, now over a team
   default.
   *(Changed 2026-12-05 by the addendum of that date: a person's own values are whole profiles of
   their own, not overrides of single values.)*
6. **Setting a team default from the page opens a pull request.** The tool writes the change in a
   working copy of its own and opens the pull request; it never writes in the person's checkout.
   The change applies once the pull request merges.
   *(Withdrawn 2026-12-05 by the addendum of that date, for now: team profiles are changed by a
   pull request written by hand, as before this addendum.)*
7. **A run that failed or was cancelled is still drawn on other computers, while it is kept**, so
   they can see that the card is stuck, and with whom.

### Settled while writing it

**Projects**

- **The computer lists its projects.** §5's one home repository becomes a list of checkouts on
  this computer, in `~/.kncode/computer.json` (below). One home repository named in
  `~/.kncode/settings.json`, as §5 has it, is read as a list of one.
- **Each project's own files hold its settings**, by §5's rules:
  - its board and column mapping come from its committed `.kncode/settings.json`;
  - its profiles come from its `.kncode/profiles/`;
  - the person's own choices for it come from its `.kncode/settings.local.json`.
- **From #539, agreed with the owner when it was split into #574 on 2026-10-22:**
  - the header shows one project's board at a time;
  - one runs-at-once limit is shared by every project, because it protects the computer;
  - a run moves only its card on the board it was started from.

  One board has one column mapping, so when two projects name the same board, the second is left
  out, with a sentence naming both on the settings page and in the start window. The tool itself
  still starts, so that a teammate's merged change cannot stop it opening.

**What stays on this computer**

Three values describe this computer:

- **a name for it**, shown on another computer beside a run this one is running, which defaults
  to the computer's host name;
  *(Narrowed 2026-10-31 by the addendum of that date: a run's pull request does not carry this
  name, so another computer does not show it beside a run.)*
- **the list of checkouts**;
- **the runs-at-once limit**;
- **the branches picked for its projects** *(added 2026-10-24: a fourth value, in the computer
  file, which never moves to a private settings repository).*

They sit in a file of their own, `~/.kncode/computer.json`. That file is never moved to a person's
private settings repository (§5, #358), which every computer of theirs reads. The user file keeps
what is the person's, such as the silence lengths, and may move there as §5 says. The port and the
data folder are in no settings file: they stay on the command line, in the environment or in
`appsettings.json` (#538).

**How a run goes**

- **A profile names an agent, a model and an effort for each role**, and the level and the loop
  limits. Its card settles which roles get a row. At least these do: the writer, the journey
  reviewer, the second reviewer and the conflict judge.
- **The conflict judge's "off"** (no agent) is a value like any other: a team default that a
  person may override.
- **The person's override** for a project sits in its `.kncode/settings.local.json`.
- **Profiles are read through the forge when the run starts**, at the head of each repository's
  default branch: the card's repository first, then the home repository, then the shipped default
  profile. The picks are chosen and checked before the run's working copy exists, and the Run
  choices need them earlier still. So a profile change reaches runs once it is merged on the
  forge, and edits in a person's checkout that are not merged do not count. This replaces two
  things in §5, for profiles only: "read from the copy the run works in, at the commit the run
  starts from", and the home repository read "as checked out". The run records the commit it read
  the profile at. A project's `.kncode/settings.json` and `.kncode/settings.local.json` are still
  read from its checkout.
  *(Changed 2026-10-24: only the personal file, `.kncode/settings.local.json`, is still read from
  its checkout. The shared file follows the picked branch on GitHub, as the addendum of that date
  says.)*
- **A run takes each value from the first of these that sets it:**
  1. the Run choices for this run;
  2. the person's override;
  3. the active profile;
  4. the shipped default profile.
- **A run records each value with where it came from**, so "which profile ran this" is still a
  complete answer, with any override shown beside it. A profile is still never mixed with another
  profile.
- **The start's existing checks apply whatever the picks came from.** In particular, a second
  reviewer on the journey reviewer's model is refused while another model can run (ADR-013 §4).
  *(Narrowed 2026-10-23 by #609: that refusal is gone; the second reviewer is only preselected on a
  different model, and a person may pick the same one.)*
- **A profile's flags, workflow and Markdown cannot be overridden.** They run on every computer
  that pulls them, and are reviewed like code (§5).
- **On first start, today's settings move once.** The level and the loop limits are set per
  computer today. A value that differs from the shipped default becomes the person's override in
  each listed project. A value equal to the shipped default is not copied, so that person follows
  the team's default from then on. Nothing changes for anyone until a project's profile sets a
  value of its own.
- **The settings page shows, for each value**, the team's default, with the profile it comes from,
  and the person's override if there is one. It offers two actions:
  - **"Use for me"** writes the override at once.
  - **"Make it the team's default"** writes the change into the project's home repository's
    profile. When only the shipped default profile exists, it is written as a new profile there.
    The tool works in a working copy in its own data folder, on a new branch, pushes it and opens a
    pull request there. It never commits to a default branch.

  The page belongs to a project, not a card. A card's repository may hold its own copy of a profile
  with the same name, which a run in that repository uses first (§5). Where one does, the page names
  that copy, and the copy is changed by a pull request in that repository.

  The board and the column mapping are still changed by hand, by pull request (§5).

**The run seen from other computers**

Every step's commit is already pushed (ADR-003), and the draft's description is already rebuilt
after each step (#144). On top of that:

- **The draft opens after the run's first pushed step**, not just before its first review, so a
  run is seen almost from its start, including a run with no review step. A step that fails or is
  cancelled has already pushed its commit, so if the run has no draft yet, the tool opens one and
  then closes it. GitHub opens no pull request before the branch has a commit, so a run that stops
  before its first push is still never seen elsewhere.
- **The run block also says**:
  - who started the run, by forge login;
  - on which computer, by the name above;
    *(Withdrawn 2026-10-31 by the addendum of that date, the owner's decision: the block names
    who started the run by forge login only, not the computer.)*
  - with which profile;
  - the run's own state.

  The run's state is one of six:
  - **under way:** a step is running;
  - **waiting on a person:** it stopped at a pause, or at a step that is a person's;
  - **failed;**
  - **cancelled;**
  - **interrupted:** in the middle of a step, the tool stopped, the agent went silent too long, or
    its allowance ran out, as the tool already records it;
  - **finished:** its pull request is ready for review.

  Adding fields keeps the block at version 1 (#302).
- **The description is rebuilt at every change of the run's state**, not only after a step that
  commits. That includes when the tool closes a failed or cancelled run's draft: the description is
  rebuilt after the close, so the closed draft says why it closed. A tool that is stopping writes nothing to GitHub, so
  "interrupted" is written when the tool next starts. Until then the description shows the run's
  last state, as for a computer that is off (*Still open*).
- **Another computer's board draws the run on its card**, read-only and with no buttons.
  - A run has one writer, the computer that ran it (ADR-011), so a pause is answered there.
  - It reads any open pull request from a run, draft or ready. It also reads a closed one that never
    merged and whose branch still exists, found by the `run/` prefix of its branch's name, when its
    state is failed, cancelled or interrupted. A run that finished with nothing to publish leaves a
    closed draft too, and is not drawn.
  - The tool deletes a run's branch when the run is discarded, so a closed pull request with its
    branch belongs to a run still kept on the computer that ran it. Releasing a run's working copy
    after some days (#91) keeps both its row and its branch, so the run is still drawn until it is
    discarded.
  - It refreshes on the board's existing 30-second poll of GitHub, in one request for several
    repositories, not one per card.
- **The card's assignee says who holds it** (§4, #341).

**What it costs**

- **A pull request's checks run on every pushed step**, wherever the repository runs checks on
  draft pull requests, because the draft now opens earlier.
- **This reverses "No server means no live picture across computers" only as far as the forge
  reaches.** Another computer sees the run as of its last change of state, not its live
  transcript.

**Working on one's own.** A person may list a project of their own beside the team's. Whether
working on one's own means more than that is #359's question.

### Still open, added by this addendum

- **Answering another computer's pause from this one.**
- **A run whose computer has been off for days.** Another computer shows its last state, with
  nothing to say that the run has stopped moving.
- **The forge's request limits**, once every open board reads every project's run pull requests
  every 30 seconds. The card that draws them measures this.

### What it changes in the cards

All of these are proposed as one group in milestone 4, under one parent card:

- **#574** (several boards in today's settings file) is unchanged, and goes first.
- **#342 is split in two.**
  - #342 keeps the settings files, the list of projects and the first-start move.
  - A new card takes the profiles: their folder, each role's pick, the level and the loop limits,
    reading the person's override, the profile switchers on the page and in the header, the Run
    choices preselecting what applies, and a run copying the active profile when it starts.
- **#426 becomes the card for the page's rows and its two actions**, which write the person's
  override and open the pull request for a team default. #122's rule
  that the profile holds the writer and the reviewer (this record's list of cards) is carried by
  the profiles card and #426.
- **#345** (the models a person offers), **#358** (a person's own settings in a private repository)
  and **#341** (claiming a card by assigning it) are read against several projects.
- **#359** stays, its questions still the owner's to answer.
- **New card:** the draft opens after the first pushed step, the run block gains who, where, which
  profile and the run's state, and the description is rebuilt at every change of state.
- **New card:** another computer's board draws a run under way elsewhere.
- **#539** closes once #574 and #342 have merged.
- **#313, #314, #375, #90 and #91** stay in the milestone, each read against `main` before it runs.

## Addendum, 2026-10-24 - a project's shared file follows the picked branch on GitHub

The owner's decision of 2026-10-24. This narrows three passages above, each marked beside it: §5's
"Files are read from checkouts on this computer" (a project's shared file now comes from GitHub),
the 2026-10-22 addendum's sentence that both settings files are read from the checkout (only the
personal file is), and "Three values describe this computer" (the picked branches are a fourth).

A project's shared file, `.kncode/settings.json`, is read from its repository on GitHub at the
branch this computer picks for it: the repository's default branch unless a pick names another.
The last copy is kept in the data folder, so a start with no network still has the boards it last
read. A project with no GitHub remote is still read from its checkout. The personal file,
`.kncode/settings.local.json`, is never committed and is still read from the checkout.

**Reading a project's settings is only a read.** A picked branch that GitHub says does not exist
cancels the actions that need that project's settings, with one sentence: "<branch> is not a branch
of <repository> on GitHub. Pick another branch." Starting a run on a card of that project's board
is refused, and a run already under way keeps working while its card moves are refused and told on
its feed (for a merge, in the merge's answer). Nothing else changes: saving other settings, other
projects, the board itself and every run already under way go on. Nothing is read from another
branch in its place, and no read changes a pick or starts or stops anything.

## Addendum, 2026-10-31 - a run's pull request names who started it, not the computer

The owner's decision of 2026-10-31, made at the card review of #598. It withdraws one line of the
2026-10-22 addendum, marked beside it: the run block's "on which computer, by the name above".

The run block in a pull request's description names who started the run by forge login, and
nothing about the computer it runs on. A pull request is readable by anyone who can read the
repository, which for a public repository is everyone, and the computer's name is its host name
unless the person sets another. The login is already public there, as the pull request's author
and the card's assignee (§4).

So another computer that draws a run under way says it runs "on another computer", not which
one. A person who runs the tool on two computers under one login cannot tell from a third which
of the two holds the run. That is accepted.

This computer's name stays one of the values that describe it (*What stays on this computer*). It
is no longer sent anywhere; a later decision may still use it on this computer's own pages.

## Addendum, 2026-12-05 - a person's own run profiles, one of them their default

The owner's decision of 2026-12-05. Setting each role for each run had become the common case:
this repository commits no profile, so every run started from the shipped default plus two
overrides, and the person changed the rest in the Run choices, run after run. The owner asked to
turn that around: **the person's default applies, and changing one run is the exception.** It
answers *Personal profiles* under *Still open*, and changes §5 and decisions 5 and 6 of the
2026-10-22 addendum, each marked where it stands.

### Decided

1. **A person keeps run profiles of their own.** Each is named by the person and holds how a run
   goes: each role's agent, model and effort (writer, reviewer, second reviewer, judge), the review
   level and the three loop limits. It holds nothing a team profile holds beyond those: no flags,
   no workflow, no Markdown, which stay the team's and are reviewed like code (§5).
2. **They are kept on this computer, in the person's own file** (`~/.kncode/settings.json`), and
   serve every project on the computer. Nothing is committed and no pull request is needed. Keeping
   them in a private repository stays with #358.
3. **One of them is marked as the person's default.** A run that names no profile uses, in order:
   the profile picked for this project (the personal file's `ActiveProfile`, which may name a team
   profile or one of the person's own), else the person's default, else the project's
   `DefaultProfile`, else `default`. A name is looked up among the person's own profiles first,
   then the team's, as §5 orders them.
4. **A profile is still used whole.** A person's own profile is not mixed with a team profile: a
   value it leaves out is the shipped default profile's, as for a team profile.
5. **The per-value override is withdrawn.** On first start, each project's `Overrides` become a
   profile of the person's own, and the override is no longer read. Team profiles stay as they
   are: switched, not edited, from the tool. They are listed beside the person's own, and can be
   copied into one to start from.
6. **Start uses the default in one press.** The Run choices are still there for one run, folded
   away behind the profile the run will use. A start may name another profile for that run only.
   A start with no choices, from any caller, gets the person's default.
7. **Opening a pull request from the page for a team default is withdrawn for now.** A later card
   may share one of the person's own profiles with the team as a pull request.

A run records the profile it used and whether it was the person's own or the team's, so "which
profile ran this" stays a complete answer. A person's own profile is not shared: other people see
only what a run that used it records in its pull request.
