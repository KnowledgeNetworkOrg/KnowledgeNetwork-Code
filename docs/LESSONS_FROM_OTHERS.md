# Lessons from others — mistakes already paid for, so this tool does not pay them again

Written 2026-09-10. **Reference material, not a decision.** The decisions it fed are in
`VISION.md` (addendum 2026-09-10) and `ADR-001-step-commits.md` (addendum of the same
date). This file holds the evidence and the stories, so the decisions can be re-argued
later without redoing the reading.

Trust: what the products do was checked by web search on 2026-09-09 and is dated
accordingly — these products change monthly, so re-check before quoting. What Orca does
was read directly from its source and migration files, cloned the same day.

## The question that prompted the reading

Should this tool support two modes — an agent loop where a second agent answers the
first agent's questions, or a gate where the run stops and waits for a person? The
reading showed that this is the question every agent-running product has had to answer,
and that they have answered it the same way.

## The moment everyone is designing for

An agent working on a task hits a point where it does not know what the person meant.
Only four things can happen next:

1. it **guesses and carries on**;
2. it **stops and asks a person**;
3. it **asks another machine**;
4. it **gives up**, and something retries or escalates.

Every product is a choice about which of these are allowed, *when*, and what the person
sees afterwards.

## What each product does

| Product | Before the run | During the run | After the run |
| --- | --- | --- | --- |
| Claude Code, a person at the terminal | plan mode: a plan, approved by the person | **asks the person and waits** | the person reads the result and replies |
| Claude Code, unattended (`-p`, the mode this tool uses) | nothing | **the question tool is refused by Claude Code itself; the agent guesses** | whatever it wrote |
| GitHub Copilot coding agent | the issue text is the whole brief | **cannot ask; guesses** | opens a draft pull request; the person comments; it revises |
| OpenAI Codex, cloud | the task text | **cannot be course-corrected** | follow-up message in the same thread |
| Devin | **asks clarifying questions, writes a plan with a confidence score, waits for approval** | runs | pull request |
| vibe-kanban (the sunset reference implementation) | nothing | the person watches the log and can type a follow-up — *from memory, not re-checked* | diff review, pull request |
| Orca | a coordinator agent plans | **all three: another agent answers, a human-only gate, and automatic retry** | a merge-ready message |

Read the middle column top to bottom. **No product that runs an agent unattended lets
it ask a question mid-run.** Each pushes the conversation to *before* (Devin, plan mode)
or *after* (Copilot's draft pull request, Codex's follow-up). The only tools where the
agent asks during the work are the ones with a person at the keyboard. Orca is the single
exception that built a mid-run channel with a machine on the other end, and that channel
is where three of its last five schema repairs are.

## Why "before or after, never during" is better, not merely common

A question asked mid-run in an unattended system has three possible fates, all bad:

- the run **hangs**, because nobody is there;
- the question is **swallowed** and the agent continues on a hidden guess — Claude Code's
  programming interface has been seen to do exactly this, answering the question with an
  empty reply (issues #50728 and #29530 on its tracker), which is worse than an open guess
  because the guess is now invisible;
- a **machine is built to answer it**, and then you own the problems Orca had.

A question asked *before* lands where a person already is: they just wrote the card. A
question asked *after* lands where a person already is: they are about to review the
result. Neither needs a mailbox, a listener, or a rule about who may answer. The
machinery cost is zero, and that — not fashion — is why everyone ends up there.

**"Ask after" has a concrete form in this tool already:** every agent step's brief ends
by demanding a list headed "Assumptions". That list is the mid-run question, asked at the
end, where the reviewer is.

**"Agent answers agent" also exists in the wild, in a different shape.** Copilot and
Codex each offer an agent that *reviews the finished pull request*. That is an agent
judging a complete result it can see whole — not answering a one-line question torn out
of context. A reviewer of a finished diff is stateless, sees everything, and needs no
fencing against the process it is talking to. This is the self-loop done the way that
works, and it is why "Codex as a reviewer" is this tool's likely second agent.

## Orca's forty schema migrations, told as what went wrong

Orca (`stablyai/orca`, MIT) is an Electron desktop application that runs many coding
agents at once, each in its own git worktree, coordinated through a local SQLite
database. A "coordinator" agent hands tasks to "worker" agents, and they talk through
that database, which works like an internal post office: every message is a row,
addressed to a mailbox. Forty migrations is what it cost them to get that post office
right. The instructive ones:

**1. Letters with no job number on them.** At first every message, task and question
went into one pile with no record of which overall job it belonged to. Fine with one
job running; with two, nobody could tell whose message was whose. The fix had to invent
a fake "job zero" and stamp every existing record with it (migration 7, and again at 40
for a second such column). *Here:* every step commit already carries a run id, so this
one is paid.

**2. A fixed list of kinds, enforced by the database.** The message table only accepts
kinds from a hard-coded list. "Question" was not on it originally. Adding one word meant
copying the whole table, deleting it and rebuilding it (migrations 8, 9, 39). *Here:* the
third outcome, `needs-input`, was reserved before any run could produce it, for exactly
this reason. The general rule: **the list of things that can happen is the expensive
thing to extend; decide it early.** Storage for things that might happen is cheap to add
later and should not be added early.

**3. Two readers, one mailbox.** Each worker had a mailbox. When a worker crashed and
was restarted, the dead one and the new one shared the mailbox, and either could take a
message. So an answer could be delivered to a ghost. The fix numbers every restart and
only the latest number counts (migration 36). *Here:* if a run is ever resumed after
waiting, the answer must be pinned to the specific step commit it answers, not to "the
run".

**4. Recording who a job went to, but not who sent it.** When the coordinator handed
work to itself, the system counted it as a worker underneath itself and tripped its own
nesting limit, refusing legitimate work (migration 37). *Here:* step commits say which
agent performed a step; they do not say what caused it — the card, a person resuming, a
retry. One extra field, cheap before real runs exist; listed as open in the decision
record.

**5. Finishing a job did not close its open questions.** Some ways of ending a task
skipped the step that closes that task's questions, so finished work showed "needs your
input" on screen forever (migration 38). *Here:* when a run ends, everything attached to
it ends. Nothing hangs off a run today except its commits, so this is free; it is the
rule to keep when something does.

**6. They deleted things too.** One migration removes an entire audit log that nothing
ever read, and five columns that nothing ever read (migration 35). *Here:* this is the
existing rule — no storage on speculation — confirmed by someone who broke it.

## Two things Orca got right from the first day

Both are one-line rules and neither ever needed a migration:

- **A human approval gate is never resolved by the machine.** Orca's coordinator is
  forbidden from auto-resolving a decision gate, because that would "defeat them as
  approval checkpoints". Whenever this tool grows its one fixed-point gate, copy this.
- **Automatic retry stops at three.** A failed dispatch is retried, a counter is
  incremented, and at three the task is marked broken and left for a person. This tool
  has no retry yet, by decision; when it does, start from this number.

## The reference that stopped

vibe-kanban, the tool this repository's board is modelled on, was sunset in April 2026
and no fork has taken it over. `PROJECT_HISTORY.md` carries the detail. The lesson is already
applied — read it, lift from it with attribution, never depend on it — and is repeated
here only so the list of lessons is complete.

## Sources

Checked 2026-09-09:

- GitHub Copilot coding agent — <https://baeseokjae.github.io/posts/github-copilot-coding-agent-guide-2026/>
  and <https://cursor-alternatives.com/blog/github-copilot-coding-agent/>
- OpenAI Codex cloud — <https://www.agent37.com/blog/codex-cloud> and
  <https://help.openai.com/en/articles/20001275-chatgpt-work-and-codex>
- Devin — <https://cognition.com/blog/devin-2-1> and
  <https://sureprompts.com/blog/devin-ai-prompting-guide>
- Claude Code unattended mode — <https://code.claude.com/docs/en/headless>; the empty-answer
  behaviour is <https://github.com/anthropics/claude-code/issues/50728>
- Orca — <https://github.com/stablyai/orca>, read directly: the core and graph table
  definitions, the coordinator's decision-gate and escalation code, the question-thread
  code, and migrations 2–12 and 35–40.
