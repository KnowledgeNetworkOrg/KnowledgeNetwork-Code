# ADR-010 — An agent's decision arrives as a button it presses, never as a word in its reply

Decided 2026-10-03 by the owner, after #217's run failed a good review and #241 made the reader
forgiving. Status: **accepted. #251 builds the first button, the Review verdict, and the isolation
in §6.** *(Changed 2026-11-01, #552: #251 merged in pull request #537 with the Review verdict; the
isolation in §6 moved to its own card, #439, merged in pull request #536. The Check's answer is
a button since #420, and a finding is one since #213; the stuck question is still read from the
reply.)*

This record **narrows**:

- the Review prompt's reply contract (`AgentPrompts.Review`, item 1): the verdict is no longer
  written on the first line;
- #217 and PR #241's `ReviewReply`: its verdict reading is retired;
- the remarks on `ClaudeCodeHarness.IsolatedSettingsAsync` and on `OpencodeConfig`, which say a run
  does not inherit the person's setup. It does today (§6). *(Changed 2026-11-01, #552: mostly no
  longer true since #439, pull request #536; what opencode still loads is under "Still open".)*

It **keeps**:

- the agent edits files and nothing else (`CLAUDE.md`, Rules). A press is an answer to the tool,
  not an action on the repository, GitHub or the machine;
- everything a person reads stays prose: the review's findings, the pull request's reviewer
  section, the step's words file;
- no step has a condition (ADR-004, ADR-008). A press decides only what a loop already decides by
  today: a REVISE goes round, anything else moves on. *(Until levels are built: ADR-013 §2.)*
  *(Changed 2026-11-01, #552: levels are built, #415; what a verdict sends round is ADR-013 §2.)*

## The problem

- **The tool learns an agent's decision by searching its reply for a word.**
  - Review: `ReviewReply.VerdictOf` looks for `PASS`, `MINOR` or `REVISE` on the first line, or on
    a line of its own before the findings.
  - Check: `AgentStepRunner.CheckVerdictOf` takes any line that starts with the letters `PASS` or
    `FAIL`, so "Passing locally, but two tests fail" reads as a pass.
  - Stuck: `AgentStepRunner.FlagOf` looks for a `FLAG:` line.

  *(Changed 2026-11-01, #552: the Review's and the Check's verdicts are presses now, and neither
  is read from the reply. The stuck question is still a `FLAG:` line, now read by
  `ReplyJudge.FlagOf`; the reading moved there from `AgentStepRunner`.)*
- **Every way a model formats its reply is another edge case.** Run `aa6da262` failed a good
  review because its verdict sat on line 3 (#217). Making the reader forgiving took a 132-line
  reader (PR #241), and that PR's own reviewer still found three holes: a verdict in backticks, an
  unclosed code block, and the board and the pull request disagreeing in one step order.
- **A mistake is found only after the agent has exited,** when it can no longer correct it.

## The decision

### 1. Decisions are buttons; words stay words

An agent step is handed a small set of tools of the tool's own, over MCP, the standard way an
agent is given tools. Each is a **button**: a name, a sentence saying when to press it, and a fixed
list of allowed values. A press with a value outside the list is refused while the agent is still
running, and the refusal says what is allowed, so the agent can press again.

The first button is the Review's verdict, `submit_verdict`, with the values `PASS`, `MINOR` and
`REVISE`. Their meanings do not change. *(Three buckets since 2026-10-13: the addendum below.)*

### 2. The tool's own web server serves the buttons

- At a private address for each step *(and, since ADR-014, each conflict judge session)*: the engine's own address, then `/buttons/<token>/mcp`, where
  the token is random and made when the step starts.
- The address stops answering when the step ends, so a press can only land on the step it belongs
  to, and a late press is refused.
- No helper program and no file. The engine is always running while a run is.

### 3. Each agent is told on its command line or in its environment, and nothing is written

- **Claude Code:** `--mcp-config` given as inline JSON text. The tool already runs it with
  `--strict-mcp-config`, so this is the only server it loads.
- **opencode:** an `mcp` entry in the configuration the tool already hands over in
  `OPENCODE_CONFIG_CONTENT`.
- The agent learns the button from its own description; the step's prompt says when to press it.

### 4. No press, no verdict: the step fails

Decided by the owner (decision A of #251).

- A reviewer that finishes without a valid press fails its step, as a review with no readable
  verdict fails today, and Resume (#74) is the recovery. *(Renamed 2026-10-06 by #305, PR #307:
  Resume for an ended run is now Retry. Marked 2026-10-13.)*
- A press counts only when the agent finished. One that crashed or timed out after pressing fails
  as it does today, as a Check's verdict already counts only when its agent finished.
- Asking the agent again is not built now. With buttons, a missed press is rare and easy to count;
  if the numbers say so, a later card adds it. *(Narrowed 2026-10-23 by #616: a Check or a Review
  that finished successfully without pressing its answer is asked once more, in the same session.
  See the addendum of that date.)*

### 5. No fallback to reading the reply

Decided by the owner (decision B of #251).

- When there is no press, the tool does **not** search the reply for a verdict word. A fallback
  would keep all of #241's guesswork alive and make the result depend on two mechanisms.
- `ReviewReply`'s verdict reading is deleted, not kept in reserve.

### 6. A run neither inherits the person's setup nor leaves anything in it

The owner's requirement (2026-10-03): the tool's button server stays isolated. It holds both
ways, for buttons and for everything else a run loads. *(Decided, not built yet: #251 builds it.
What "the person's setup" covers, and where the tool may write, is the addendum of 2026-10-12.)*
*(Changed 2026-11-01, #552: built by #439, pull request #536, which took it over from #251. What
opencode still loads is under "Still open".)*

- **Nothing left behind.** No file is written into the person's own settings or into the working
  copy. The tool keeps what it needs in its own folder (`%LocalAppData%\KnowledgeNetwork-Code`).
  Each agent's own session history, which it keeps for every run, is run history, not preferences.
- **Nothing leaking in, Claude Code.** `--settings` adds to the person's settings; it does not
  replace them. Today the person's reply style and plugins load into every run, and so does their
  personal `CLAUDE.md`. A run is launched with:
  - `--setting-sources project`, so the person's own settings file is not read, while the
    repository's is;
  - `--settings` as inline JSON, `claudeMdExcludes` naming the person's own `CLAUDE.md`, and
    `autoMemoryEnabled: false`;
  - `ENABLE_TOOL_SEARCH=false`, so the buttons are listed whole from the start rather than found
    by a search the agent might skip.
- **Nothing leaking in, opencode.** opencode reads its global configuration folder whatever it is
  told, and with it the person's instructions, skills, commands and plugins. A run is launched
  with:
  - `XDG_CONFIG_HOME` pointed at a folder of the tool's own, which holds one empty `AGENTS.md`.
    opencode reads the first personal instruction file it finds, so the person's own, and the
    person's `CLAUDE.md` behind it, are never reached;
  - `OPENCODE_DISABLE_CLAUDE_CODE_SKILLS=1` and `OPENCODE_DISABLE_EXTERNAL_SKILLS=1`;
  - only the `provider`, `enabled_providers` and `disabled_providers` parts of the person's own
    opencode configuration copied into `OPENCODE_CONFIG_CONTENT`, so the model providers they set
    up stay reachable and nothing else of theirs loads. Their sign-ins live in opencode's data
    folder, which does not move.
- **The repository's own instructions still load,** for both agents: they are part of the work.

### 7. The last press counts, and the press beats the prose

- An agent may press again to change its mind. The last valid press before it exits is the verdict.
- When the prose disagrees with the press — PASS pressed, a Must fix listed — the press wins.
  Noticing the disagreement can come later.
- The verdict is stored on the step, so the pull request and the board read the same value after
  a restart, rather than reading the reply again.

### 8. One button first

Decided by the owner (decision C of #251).

- #251 builds the Review verdict alone. *(Changed 2026-11-01, #552: #251 merged, pull request
  #537. The Check's button is built by #420 and the finding button by #213.)*
- The Check's PASS or FAIL and the stuck question (`FLAG:`) become buttons in later cards, under
  this record. #101 (the tool runs the build itself) may make a Check button unnecessary. *(Since 2026-10-13 a
  Check presses each failure as a finding, ADR-013 §1.)* #213's
  findings ledger is the natural next button, "report a finding".

## The trial it rests on

On 2026-10-03, outside the repository, a throwaway button server offered `submit_verdict` and
refused the first press on purpose.

- **Both agents pressed and recovered.** Claude Code 2.1.289 (Sonnet 5.5) and opencode 1.18.34
  (`opencode-go/deepseek-v4.1-flash`) each reviewed a file with a planted bug, pressed REVISE, read
  the refusal, pressed again, and wrote their findings as prose.
- **Isolation, measured by asking the agent** whether its instructions held the person's heading
  ("Personal Agent Defaults") and a stand-in repository's ("Project Marker Rules"):

  | Launched | Person's style and plugins | Person's instructions | Repository's instructions | Button |
  | --- | --- | --- | --- | --- |
  | Claude Code, as today | loaded (10 plugins) | loaded | loaded | found by search |
  | Claude Code, §6 | not loaded (3 built-in plugins) | not loaded | loaded | listed, pressed |
  | opencode, as today | — | loaded, and 16 of the person's skills | loaded | pressed |
  | opencode, §6 | — | not loaded, 1 built-in skill | loaded | pressed |

- **Nothing was left behind:** the person's five settings and instruction files had the same
  SHA-256 fingerprints before and after, and no trace of the server or its address was found in
  their configuration.
- One run of each, with the person's empty opencode configuration. Copying a real `provider`
  section was not exercised.

## Considered, and not taken

- **A more forgiving reader.** #241 is that, and its review found three more holes. Each new model
  is another round.
- **A structured reply,** the whole reply as JSON. Claude Code can ask for one; opencode cannot,
  and the findings are prose a person reads.
- **A helper program serving the buttons** over standard input, as most MCP servers are. It is a
  file to ship and a channel back into the engine; the engine's own server is already running.
- **Asking again when there is no press,** and **reading the reply when there is none.** Decisions
  A and B (§4, §5). *(Narrowed 2026-10-23 by #616: the first is built, once and in the same
  session, for a Check or a Review that finished without its answer. The second is not. See the
  addendum of that date.)*
- **Loading the person's whole opencode configuration underneath,** as today. It loads their
  instructions, skills and any MCP server they add later.
- **`--bare` or `--safe-mode` for Claude Code.** `--bare` never reads the sign-in, so a run could
  not start; `--safe-mode` turns off every MCP server, the buttons with them.

## What it costs, honestly

- **A review depends on the agent supporting MCP tools.** Both supported agents do; a third must too.
- **The engine's address must be reachable from the agent.** It is local, and already reachable.
- **opencode's child processes see the tool's configuration folder,** not the person's. A program
  the agent runs that reads its own settings from there — git's global ignore file, on the owner's
  machine — does not find them. The agent is denied git; the tool's own git calls are unaffected.
- **The person's other opencode settings no longer apply to a run,** a default model or a
  permission among them. The tool sets its own of both.
- **The verdict is a new stored word** on a step (`RUN_STORE_DESIGN.md` §5).

## Still open

- Whether to count missed presses, and at what rate to add asking again. *(Changed 2026-11-01,
  #552: settled by the addendum of 2026-10-23, one extra ask.)*
- The Check and stuck buttons, and #213's finding button, each a card of its own. *(Changed
  2026-11-01, #552: the finding button is built (#213) and the Check's (#420). The stuck button
  is still open.)*
- Whether the person's `~/.claude/rules` folder needs excluding too. The owner has none.
- *(Added 2026-11-01, #552, from #439's review, pull request #536:)* opencode still loads a
  `.opencode` folder in the home folder and a file named by `OPENCODE_CONFIG`, and probably one
  named by `OPENCODE_CONFIG_DIR`. A relative `{file:}` reference in a person's own provider
  settings stops every opencode run. The same review found that, in a fresh folder Claude Code had
  not been told to trust, the repository's own `.claude/settings.json` did load in `-p` mode,
  which the trust note in the addendum of 2026-10-12 does not expect.

## Addendum, 2026-10-12 — what "the person's setup" is, and where the tool writes

Accepted by the owner on 2026-10-12, after a review of the standing rules found §6 could be read
two ways. Read word for word, "No file is written into the person's own settings or into the
working copy" forbids what ADR-007 and ADR-011 require, a run's record under `.kncode/runs/` in
the working copy, and could be read to forbid the personal settings files ADR-012 §5 has the tool
write. Read as the agents' own setup, it fits them all. This addendum takes the second reading and
writes it down.

- **The person's setup is each agent's own configuration**, and nothing else:
  - Claude Code's: the person's `~/.claude/` folder (settings, `CLAUDE.md`, rules, plugins,
    skills, memory) and `~/.claude.json`;
  - opencode's: its global configuration folder and configuration file.
- **The tool never writes into it**: not during a run, not from the Settings page, and not when a
  person presses a button. A change there is the person's to make, in the agent itself.
- **On this computer, the tool writes only what is its own**:
  - its folder on this computer, `%LocalAppData%\KnowledgeNetwork-Code` (the working copies, the
    logs, the runs database);
  - `~/.kncode/`, and in the home checkout `.kncode/settings.local.json` with its line in
    `.git/info/exclude` (ADR-012 §5);
  - in a run's working copy, the agent's edits and the run's own record under `.kncode/runs/`
    (ADR-007, ADR-011). §6's "nor into the working copy" means no agent configuration file is
    written there for a run: no `.claude/settings.local.json`, no `.mcp.json`, no `opencode.json`.
    The settings an agent needs travel on its command line or in its environment (§3, §6).
  - `.kncode/settings.json` and `.kncode/profiles/` are committed files, changed only by a pull
    request (ADR-012 §5).
    *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: the settings page may open that pull
    request for a profile, from a working copy in the tool's own folder, never in the person's
    checkout.)*

  What it writes on the forge, branches, pull requests and their comments, a card's assignee,
  and a person's private settings repository, is ADR-012 §3 and §5's, and this list does not
  touch it.
- **What an agent itself writes about its own sessions is the agent's**: its session history,
  and any record it keeps of the folders it ran in. It writes them for every run, as §6 says; the
  tool neither writes them nor prunes them. **A lasting cost, accepted:** they grow with every
  run's working copy, for example Claude Code's session history under `~/.claude/projects/`, and
  nothing in the tool removes them; the person clears them in the agent if they want them gone.
- **What it settles: #172.** The fix decided there on 2026-10-02, a "Trust this repository" button
  that sets `hasTrustDialogAccepted` in `~/.claude.json`, writes into the person's setup, so it is
  not built. The card keeps its first half: Claude Code's trust warning shows as a quiet note, not
  a red error. Trusting the tool's copy of a repository stays something the person does in Claude
  Code itself, as the warning's own text says. The effect of not trusting it is nothing today,
  because a run already passes `--permission-mode bypassPermissions`. **The lasting cost:** until
  the person trusts that copy themselves, Claude Code ignores the repository's own
  `.claude/settings.json` permission list in runs, and by #172's comment of 2026-10-02 its hooks
  too. Once §6 is built and runs read only the repository's settings, that is the only way the
  repository's own permission list and hooks could apply to a run.

## Addendum, 2026-10-13 — three buckets, and what the verdicts mean with them (ADR-013)

§1 said the verdicts' meanings do not change. #328's decision 2 (owner, 2026-10-13) adds a third
bucket for findings, so they are said again here. The rules are in
`ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md` §2.

- **A finding is Must fix, Optional or Nit.** Nit is new: minor, such as wording, naming or layout.
- **The verdict names the worst bucket with anything in it:** REVISE, at least one Must fix; MINOR,
  no Must fix and at least one Optional; PASS, no Must fix and no Optional, with Nits allowed.
- **The verdict no longer ends the loop on its own.** The run's strictness level says which buckets
  must be empty (ADR-013 §3), and every level but Minimal ends with a second reviewer's sign-off.
  "A REVISE goes round, anything else moves on" stays true until levels are built, and under
  Minimal after.
- **The finding button (§8, #213) carries the bucket**, so the tool knows a Nit without reading the
  prose (§5).

## Addendum, 2026-10-13 — locked files wait for a person's Allow

Decided by the owner on 2026-10-13, after a review of the runs since 2026-09-25 found the run's own
agent had changed a rule document or an ADR in 24 of 27 runs, 11 of them rewriting decision text in
place without a date, and the run's reviewer had flagged it 3 times. Most of those edits were asked
for by the card, so neither the prompts nor the review could stop them. The owner's permission to
change such a file is a decision, so by §1 it arrives as a button press.

- **Three tiers, listed in the repository's `.kncode/locked-files`:**
  - **Locked:** a run never keeps a change to it until a person presses Allow. A card asking for
    the change does not grant it. The list file is always locked, so a run cannot unlock a file
    by editing the list in the same change. *(Narrowed 2026-10-22 by #576: a card that names a
    locked file may ask a run to change it, and an editing step (Edit, Fix, Fix after a Check)
    makes that change; it is still held until the person answers Allow or Drop. See the addendum
    of that date.)*
  - **Named by the card:** a run keeps the change when the card's title or words name the file, by
    its path or its name; otherwise it is held like a locked file.
  - **Free:** everything else.

  A repository without the file locks nothing. The list is the repository's, so a change to it is
  made by a person's pull request. *(Narrowed 2026-10-22 by #576: a card that names the list may
  also ask a run to change it, and that change is held until the person answers Allow or Drop.
  See the addendum of that date.)*
- **The tool checks at each agent step's commit**, in deterministic code and whatever the agent:
  the files the step is about to commit, against the list as the step's starting commit has it.
  *(Narrowed 2026-10-14 by ADR-014's addendum of that date: against the list as the run's base
  has it with the changes to it the person Allowed, never a held change to it; an Allow covers the
  file's content at the answer; and Land checks the branch's whole change once more, on its
  arrival.)*
  Files a base merge brings in cleanly are not the agent's change, so a Resolve is judged only on
  what it changed beyond them: a file left in conflict is the agent's, since the agent wrote it.
  Dropping one puts back the run's side, so the base's change to that file is lost with the
  agent's; Allow, or a pause to resolve it by hand, is the answer there. The run's own record
  under `.kncode/runs/` is never a change. *(Changed 2026-10-14 by ADR-014's addendum of that
  date: Drop restores the file's allowed version, the base as last merged in with the changes the
  person Allowed, so the base's change is kept.)*
- **A held file stays on the machine.** The step's commit names each held file in a `Held` trailer
  (narrowing ADR-001's commit shape), and that commit is not pushed until the person answers
  (narrowing ADR-003's "pushed as it finishes"). The answer's push carries it. *(Reversed
  2026-10-14 by ADR-014's addendum of that date: the held commit is pushed as it finishes, and Land
  does not publish while a held file is unanswered.)*
- **The person decides at a decision the tool inserts directly after the step**, before anything
  the step's loop adds, so nothing builds on a change the person has not allowed:
  - **Allow** keeps the change.
  - **Drop** puts the held files back as they were before the step, in the answer's own commit.
  - **Pause run** rests the run, as at any decision.

  A step that ends the run gets no decision, because a retry puts its files back anyway.
  *(Changed 2026-10-14 by ADR-014's addendum of that date: the decision is no longer inserted
  directly after the step. Later steps build on the held change, and each held file is answered
  Allow or Drop inside the one pause at the conflict judge's next moment, at the latest at the
  arrival at Land that publishes. Drop restores the file's allowed version: the base as the run
  last merged it in, with the changes the person Allowed. A retry puts back only the failed step's
  own files; a file an earlier step held stays held.)*
- **What it narrows in ADR-009.** §6's origins gain one of their own, `LockedFiles`. It is not a
  loop: it adds no rounds, every loop's count passes over it, and its answer drops no steps. §2 and
  §5 gain two events, `Allow` and `Drop`, which answer only this decision; a loop's Continue answers
  are refused at it. The decision sits in the held step's stage, so §1's stage rule holds.
  *(Changed 2026-10-14 by ADR-014's addendum of that date: there is no separate decision. Allow and
  Drop answer each held file inside the one decision, which sits where the judge's moment falls.
  Continue without resolution is refused there while a held file is unanswered; Continue with
  feedback is not, and the file is asked again.)*
- **What it narrows in ADR-013, ADR-014, ADR-008 and VISION.** It is a third decision outside a
  loop, beside ADR-013 §8's cost ceiling and conflict judge, with its own three choices (Allow,
  Drop, Pause run) in place of §8's. It is never combined with another reason to ask: it comes first
  and alone, directly after the step, and any loop's, cost ceiling's or judge's reason after the
  same step is ADR-013 §8's one decision, after it. The same marks go beside ADR-013 §8, ADR-014 §5,
  ADR-008 §5 and VISION's addendum of 2026-10-13. *(Reversed 2026-10-14 by ADR-014's addendum of
  that date: it is combined. Each held file is one more concern in ADR-013 §8's one decision, beside
  the loop's, the reviewers' and the judge's.)* *(Withdrawn 2026-12-09 by the owner, #859:
  ADR-013's addendum of that date; there is no cost ceiling's pause, so this bullet's "cost
  ceiling's reason" is withdrawn.)*
- **An ADR changes only by a mark or an addendum.** When a locked document needs to change, its old
  text is never rewritten or deleted: the change is a dated mark beside the passage (Narrowed,
  Superseded, Amended, Reversed or Changed, with the date and the card or ADR that did it) or a
  dated addendum at the end. A document too marked to read is remade instead: a new one holds the
  current rule, and the old one is marked superseded and retired (`docs/README.md`). An agent in a
  run proposes such a change in its reply and does not make it; the person makes it, or allows it
  at the decision. *(Narrowed 2026-10-13 by #436, once: the owner removed the addenda and dated
  notes card runs had written into the ADRs, which were never meant to be there; restated each
  sentence a run had changed in place as it now holds, with the card named; and trimmed ADR-008's
  sections ADR-013 replaced to a line each. Their text is in git history.)* *(Narrowed 2026-10-22
  by #576: an agent in a run makes such a change where its card names the file and asks for it, as
  a dated mark or addendum, never by rewriting old text; the tool holds it for the person's Allow
  or Drop. See the addendum of that date.)*
- **Not covered yet:** the tool's own commits (a cancel's, a retry's, landing's), and a person's own
  pushes and interactive sessions. A check on the forge for those is left open, as is a path-scoped
  deny on the agents' file tools, which would not stop a file written through the shell. The
  commit check holds either way. Also open, as neither is built: a reader's edit the tool commits
  apart (ADR-013 §5, ADR-014 §1), which is not an agent step's commit, and whether the conflict
  judge (ADR-014 §2) runs before or after a locked-files decision. *(Changed 2026-10-14 by
  ADR-014's addendum of that date: the last is settled, as there is no separate decision. The
  others are no longer published unanswered once they are in the run's working copy: before it
  publishes, Land compares each locked file there with its allowed version, whoever changed it. A
  person's push to the run's branch from elsewhere is not seen by that check. They are still
  pushed to the run's branch unchecked, and the forge check and the deny stay open.)*

## Addendum, 2026-10-22 — a card can ask for a change to a locked file it names

Decided by the owner on 2026-10-22, after #570's run (PR #575) stopped at a conflict judge's
question. Its card asked the run to write ADR-013's addendum, but every editing step was told not
to change a locked file even where the card asked, so the Allow or Drop the card counted on never
came: only a change to a locked file brings it. The person had to make the change by hand. Built by
#576.

- **A card may ask a run to change a locked file by naming it**, by its whole path or its file name
  as a word of its own, the test a file named by the card already meets (`LockedFiles.Names`). An
  editing step (Edit, Fix, Fix after a Check) then makes that change and nothing more in the file;
  a Resolve is not told it may. A locked file the card does not name is left as before, and the
  change the step would make goes under its Assumptions. An ADR's number alone does not name its
  file.
- **The hold does not change.** Every change to a locked file is held, named or not, and the run
  does not publish until the person answers Allow or Drop. The list file stays always locked; a
  card that names it may ask for a change to it, held like any other. So the addendum of
  2026-10-13 is narrowed: a card asking for the change now lets the run make it, and still does not
  let the run keep it without the person's Allow.
- **An ADR still changes only by a mark or an addendum.** The change a card asks for in an ADR is a
  dated addendum at the end or a dated mark beside the passage; its old text is never rewritten or
  deleted.
- **The reviewers.** A change the card asks for in a locked file it names is the card's like any
  other, so a missing one is a gap. The change is not a finding because it touches a locked file,
  since the tool holds it, but an ADR's old text rewritten or deleted is a Must fix finding. For a
  listed file the card does not name, neither a missing change nor a change made is a Must fix
  finding.
- **Not changed:** what a Resolve or a Check may change, the guard (`LockedFilesGuard`), the
  conflict judge and the pause.

## Addendum, 2026-10-23 — a missed press by an agent that finished is asked once more

Decided by the owner on 2026-10-23, after run `066ec218` of #608. Its Check, on opencode with
`opencode-go/deepseek-v4.1-flash`, ran 32 minutes over 11 turns: the build and 2,716 backend and 89
frontend tests passed, its report said "Failures: none" and its last reasoning said PASS. The
engine log said `0 presses, verdict (null), check (null)`; the session had ended with the finish
reason `stop`. The step failed at once, review and land never ran, and nothing on record said
whether to retry or accept. That is the number §4 said would decide it, and it says a small model on
a long session can do the whole job and forget the last press. Built by #616.

- **One extra ask.** When a Check or a Review agent finishes successfully, its session id is
  recorded, and its own answer is still missing (a Check's answer, a Review's verdict; findings
  pressed without it do not count), the tool starts the agent again on that session and sends one
  short message. The message says the answer was not pressed, that the work is done so nothing is to
  be run again and no file changed, that any failure or finding not yet pressed is pressed now, and
  that the answer is pressed once. It is asked once only and given ten minutes. The same buttons
  stay open, and the launch is the first one's in everything else. §4's last bullet is narrowed
  to this; nothing else is asked again, not a Plan, an Edit, a Fix or the conflict judge.
- **A best effort.** If the ask is not answered, or the second run does not finish, the step fails
  as §4 says, with the same reason and no third ask. A crash, a cancel, a timeout, an allowance stop
  and a missing session id are not asked again.
- **A press still counts only when the agent finished.** One that presses and then crashes or times
  out on the extra ask fails the step, as in §4's second bullet.
- **The words are never read.** The extra ask is not a fallback to the reply: §5 stands. Only a
  press is the answer, and the message tells the agent so. The step keeps the words of its first
  run, which later steps read; the closing words of the second are dropped. A second ask that does
  not finish keeps its own words instead, so the step fails with that run's reason, as today.
- **ADR-008 §6 is untouched.** Each step still starts its own agent process and ends it, and no
  session is resumed across steps. The extra ask continues the one session of a step that has just
  ended, inside that step.
- **ADR-003's continue-the-session is built for this one purpose only.** That ADR left it unbuilt
  until a real failure showed the retry loses too much. This failure is that, for this one case; a
  retry of a failed step still begins from its checkpoint and a fresh session.
- **What shows.** The step's sentence says "The answer came on a second ask.", and the engine log
  has a line when the ask is made and one when it is answered or not. Nothing new is stored, so a
  model that keeps needing the ask is found by reading the log and the sentences.

## Addendum, 2026-10-27 — the newer `providers` key is kept too

Accepted 2026-10-27 with #715. opencode 2 names the provider map `providers`; the older `provider`
key still works. §6's list named only the old key, so a run would have dropped a provider the
person defined under the new one. The tool now copies `providers` as well as `provider`,
`enabled_providers` and `disabled_providers`.

The tool still copies nothing else. For a chosen compaction point it may add or change
`limit.context` on the model entry, and set `compaction.auto`, inside `OPENCODE_CONFIG_CONTENT`.
That is the generated configuration handed to the launch, not a write to the person's own files,
and it changes only that generated configuration.

## Addendum, 2026-11-01 — a button card says what every combination of presses means

Accepted by the owner on 2026-11-01, with #552; proposed on 2026-10-20 while #420 was reviewed.
§7 settles a press against the reply's words ("the press wins"), and "the last press counts"
settles one button pressed twice. Nothing settled one button's press against another's. #420
found two such cases in the Check: PASS pressed with a failure also pressed, which is now refused,
and FAIL with no failure pressed, which is now one unnamed failure.

- **A card that adds a button, or offers an existing one to a new kind of step, says what happens
  for each combination of that step's presses,** no press at all included, and which combinations
  the tool refuses while the agent is still running.
- **What it is for:** an undefined combination is decided by whoever writes the code, and a run
  can then fail or pass on a guess. Settled in the card, it is reviewed before it is built.
- **What stays:** §4 (no answer press, no verdict, as narrowed by the addendum of 2026-10-23),
  §5 (no reading the reply), §7 (the last press counts, and the press beats the words).
