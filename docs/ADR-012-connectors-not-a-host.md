# ADR-012 — The tool is connectors and setup, run by each person on their own machine

Decided 2026-10-09 by the owner, in a conversation about sharing the work once a second person
joined the team, and revised the same day with the owner's answers to the first draft. §1 and §5
gained where a person's own settings are kept on 2026-10-10. Status:
**accepted: §1 to §7. Open: the questions listed at the bottom.** The cards are named under *What it changes in the cards*.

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
- **A connector's live output is shown, not translated.** The board may show an agent's transcript
  as the agent writes it, but nothing in the tool decides anything from it, and the tool keeps no
  common vocabulary for every agent's tool calls and thinking. A change to an agent's output
  format can then break a view, never a run.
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
- **Files are read from checkouts on this computer**, as Claude Code reads `.claude/`. The home
  repository is read as checked out, edits not yet committed included, and a change reaches the
  other computer once that computer has pulled. The card's repository is read from the copy the
  run works in, at the commit the run starts from. A home repository with no
  `.kncode/settings.json` runs on the shipped defaults.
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
- **The settings page switches profiles.** The active profile is the one named in the personal
  file, else the shared file's default, else the shipped default profile; both files are the home
  repository's. If the named profile is
  gone after a pull, the tool uses the next one down and says so on the page. The page writes only
  the personal file and the user file, never the shared file or a profile, and shows each value
  with the file it came from. The header shows the active profile and switches it too.
- **Settings merge; a profile doesn't.** A profile is used whole, never mixed with another: a value
  it leaves out falls back to the shipped default profile. That keeps "which profile ran this" a
  complete answer.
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

  The choice moves where the two files are kept, not their place in the merge. Nothing secret is
  ever written there: sign-ins, tokens and keys stay on each computer with each agent and forge
  (§1). Switching copies the files across and deletes nothing; the person removes the old copy if
  they want it gone.
- **Moving off `%LOCALAPPDATA%` happens once, on first start.** The runs-at-once and silence values
  are copied to `~/.kncode/settings.json`. The board and status mapping are shown on the page, for
  the person to commit into `.kncode/settings.json`. The old file is then left alone.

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
- **Personal profiles** (§5): decided to come after the shared ones (owner, 2026-10-09), once
  the preconfigured set proves too stiff. Open: where they are kept and how they are edited; the
  person's private repository (§5) is the obvious place.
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
