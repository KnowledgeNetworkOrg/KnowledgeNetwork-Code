# ADR-006 — The agent belongs to the step, and a run only carries a default

Decided 2026-09-18. Status: **accepted; the cards are named at the bottom.** Open parts are
listed there and are open on purpose.

This record **extends** `ADR-004-steps-are-an-editable-list.md` §5 (*"position, kind, name,
performer, and any per-step setting"*) and its addendum of 2026-09-15 (*a reviewer may be a
second fresh session or a different vendor*). It **agrees with** `ADR-001-step-commits.md` §3,
whose `Agent` trailer is already written per step. It **re-reads** the `Agent` field that
`#115` put on the run as the run's *default* rather than the run's fact; the storage is kept,
not reversed.

## The problem

`#115` named the agent on the run — one name for the whole run — because when opencode
arrived a run used one agent, and opencode only had to be reachable. It was the smallest thing
that let a second agent exist. It is not the shape this tool is heading for:

- **A review should be able to be a different agent from the one that wrote the code.** The
  point of a reviewer is independence, and a different model — or a different vendor — is a
  stronger form of it than a fresh session of the same provider. `ADR-004`'s addendum of
  2026-09-15 says exactly this and leaves the different-vendor option open.
- **Different stages may run under different agents** — a planner, an implementer, a
  reviewer — without that being three separate runs.
- `#81` asks whether a cross-cutting architecture reviewer is a separate agent, which cannot
  be answered while the agent is a property of the whole run.

So "which agent produced this" is a fact about a **step**, and it belongs where the rest of a
step's facts already live.

## The decision

### 1. A step names the agent and model that perform it

`RunStep` gains `Agent` and `Model`, both optional. A step that names neither is performed by
the run's default. The step's **kind** still chooses the prompt and the verdict; the agent only
chooses who acts on it, so `ADR-004`'s dispatch by kind is untouched.

### 2. The run keeps a default, and it is still Claude Code

`Run.Agent` stays, and so does the database column and version 2 that `#115` wrote. It is
re-read as **the run's default agent**, not the run's whole identity: a run started with no
choice is a Claude Code run, exactly as today. A run-level default model may join it later;
until a chooser exists there is nothing to set it from.

### 3. A workflow sets it per step, and a run copies it

`WorkflowStep` gains agent and model, which is the "per-step setting" `ADR-004` §5 reserved.
The run copies them at start like the rest of its list, so editing a workflow never rewrites a
run already stored — the same rule `ADR-004` §5 already sets for everything else on a step.

### 4. The agent is resolved when the step runs, and a model is an override

`AgentStepRunner` asks the registry for `step.Agent ?? run.Agent` instead of the run's name
alone. The chosen model travels with the request — `AgentRunRequest` gains `Model` — and each
runner uses it in place of its configured default. Nothing above the runner needs to know which
CLI a name means; that was already true and stays true.

### 5. Storage costs nothing new

A run's steps are stored as one JSON list, so two optional members are a **list that grows a
field**, which `RUN_STORE_DESIGN.md` already allows: an old row lacks them and reads as null,
which means "the run's default". There is **no database migration and no version change**. The
only schema already in place is `Runs.Agent`, and it does not move.

### 6. The fixed rule does not move

Whoever performs a step, the central rule is the same: **the agent edits files and nothing
else** — git, the GitHub CLI and docker denied, and it may not stop to ask a question. `#112`
states this as the one thing a person may not choose, and this record keeps it: making the
agent per-step must not make the deny list per-step, and for opencode the deny list stays in
the agent definition the tool hands over, out of a repository's reach.

### 7. The granularity is a stage's, not a sub-part's

In practice the agent changes between **stages** — a planner, an implementer, a reviewer — not
between a step and a "self review" or the implementation work inside it. The field lives on the
step anyway, for two reasons: kind, stage, performer and position already live there, so there
is no second concept to invent; and a review round **is** a step *(since 2026-10-13, a round's reviews
are its reviewers' steps, one or two: ADR-013 §4)*, so the one thing the owner
asked for — a different agent reviewing — is a step-level fact by construction. A run that
wants one agent per stage simply sets the same agent on each step of that stage.

## What is shown, and where

| Surface | What it says | State |
| --- | --- | --- |
| the step commit's `Agent` trailer | the agent and its version, per step | already written per step |
| the run record `.kncode/runs/{id}.md` | the agent on each step; named once at the top when every step agrees | to do |
| the pull request body | the agent that performed each listed step | to do |
| the run board | the agent on each step; the run card names one agent when they all agree, and says "mixed" when they do not | to do |

*(Built 2026-09-20 by #121, pull request #130: the three "to do" rows above. Marked 2026-10-13.)*

Two words for two things, deliberately: the **stored step** holds the registry name (`claude`,
`opencode`), which is what the registry dispatches on, and the **trailer** holds the human
description and version (`claude-code 2.1.269`), which is what a reader wants.

## What it costs, honestly

The schema impact is near zero and the code change is small: resolve the runner per step and
thread one `Model` through the request. The real cost is that **"which agent did this run use?"
stops being one field.** The answer is uniform or per-step, and every surface that used to
print one name now has to decide what to print when the steps disagree. The rule chosen here:
name the agent when they agree, say "mixed" when they do not, and let opening the run show the
per-step truth.

The second cost is that the chooser `#112` gains a shape rather than being a single dropdown:
a **run-level default**, chosen on the board or in Settings, and a **per-step override**, which
belongs to the workflow editor (`#78`) because it is part of a list a person edits, not to the
Run button.

## The cards

Held under `#113`, in this order:

1. **A run resolves the agent for each step, and the run's name is a default** — §1, §2, §4,
   §5's storage, and the per-step validation at start (a step naming an unknown agent is refused
   before any run exists, as the run's name already is). No visible change on its own.
2. **A workflow step carries its agent and model** — §3, with the workflow (`#77`; a profile's
   file since ADR-012 §5, not a table) it
   belongs to.
3. **Show which agent did each step** — the run record, the pull request and the run board above.
   This is the second "still to do" of `#113` and becomes per-step rather than one name.
4. **Choose the agent and model** — `#112`'s feature, now a run-level default plus the
   per-step override `#78` edits. Needs `#114` for whether an agent is installed, signed in and
   ready before a run is allowed to name it.

The review cards use this directly: **`#59`** and **`#98`** choose the agent for the Review
step, and **`#99`** fixes what a Review reports; a different reviewer agent is now a setting on
that step rather than a redesign.

## Still open

- **Whether a model is chosen separately from an agent, or always implied by it.** The field
  shape allows a step to name a model without naming an agent; whether the interface offers
  that is `#112`'s and `#114`'s question.
- **Where the list of models comes from** — typed in, or asked of each CLI. `#114` carries it.
- **Whether the run-level default survives once per-step is the norm**, or is replaced by the
  workflow naming an agent on its first agent step. Not decided; keeping it costs one column
  that is already there.
- **Whether a different agent changes how a step is judged.** It should not: `AgentStepRunner`
  decides by kind, and a review that wants a different test of the reviewer is a different kind
  of step, not a different agent. Recorded so nobody keys a verdict off the agent's name.

## Addendum, 2026-09-19 — what a step ran with

Added while building the surfaces above (`#121`, pull request `#130`), at the owner's request:
each agent step now also shows **what it actually ran with** — the program and its version, the
model, and the effort.

- **A step records it when it ends**, as `RanWith` on the stored step: the program and version
  (the same words as the `Agent` trailer, `claude-code 2.1.269`), the model that ran, and the
  effort it was launched with. Kept apart from the step's `Agent` and `Model`, which say what it
  *asked* for. Like them it is one more field in the step list's JSON, so no database upgrade.
- **"What it got" only genuinely differs from "what it asked for" on Claude Code.** Claude Code
  announces its model when it starts and that announcement is what is stored, so the two can
  really disagree. opencode announces nothing, so what is stored for it is the model it was
  *launched* with — the step's own choice, or the configured default when the step named none.
  Still worth storing, because that default is something the step itself did not know; it is just
  not an independent report. Where nothing is announced and nothing was asked for, the field is
  left empty: no placeholder is invented, because a guess printed beside real values reads like
  one of them.
- **So "two words for two things" now has a third place.** The stored step still dispatches on
  the registry name; it additionally carries the human description, because a run judged by
  comparing it with others needs the version and model it got, not only the one it named.
- **Effort is Claude Code's `--effort` and opencode's `--variant`**, opencode's own word for the
  same idea. The tool passed no variant to opencode before this; there is now an optional
  `Opencode:Variant` setting, empty by default. Left empty, the provider's default applies and no
  effort is recorded, rather than a guess.
- **Steps stored before this** have no `RanWith` and show what they asked for, as before.

## Addendum, 2026-10-04 — a step that names only a model

Settles half of the first "Still open" question (`#179`, pull request `#255`). A step may name a
model without naming an agent, and it then takes the agent chosen at start: the reviewer on a
Review, the writer on every other agent step. Nobody configured that pairing, so it is judged
like a model chosen at start, not like a step's own configuration:

- **Refused at start when that agent does not offer the model**, in one sentence that names the
  step, before a run exists. On a Review whose reviewer nobody named, the sentence also says where
  the reviewer came from, because the person never chose it: the agent not writing the change, or
  the writer again because no other agent was available, with that agent's own reason.
- **Stored as the agent spells it**, matched without case, as a model chosen at start is. opencode
  does not take `OpenCode/Big-Pickle` for `opencode/big-pickle`, so keeping the workflow's spelling
  would only move the failure to the step.
- **Never dropped or swapped** for one the agent does offer: that would silently change what the
  workflow asked for.
- **A step that names its own agent is still not checked**: that pairing is the workflow's own
  configuration (`#162`).

Whether the interface offers a model on its own is still `#112`'s and `#114`'s question. Claude
Code's list is four short names, so a full Claude model id is refused here as it is in the Run
panel; whether that list should count as complete is `#256`.
