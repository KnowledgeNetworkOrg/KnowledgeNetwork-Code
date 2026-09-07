# ADR-001 — Steps hand off through git commits

Decided 2026-09-06. Status: **accepted, with named gaps.** What is still open is listed at
the bottom, and it is open on purpose rather than forgotten.

This is the first decision record in this repository. It follows the workspace convention
`ADR-NNN-*.md`: later decisions extend or supersede earlier ones, they do not silently
rewrite them.

## The problem

A run is not one agent call. Doing a card means a sequence of steps — read the issue,
change the code, check the change, and in time more than that. Something has to define
what one step hands to the next.

Two kinds of data come out of a step, and they are nothing alike.

The first is the **live churn**: everything the agent says and does while it works. It is
large, it is only interesting while it is happening, and nobody wants it kept forever.

The second is the **result**: what the code looks like now, and what changed to get there.
It is small, it is what the next step actually needs, and it has to survive.

Storing the first is waste. Losing the second breaks the pipeline. They need different
treatment, and where the line falls between them is the design question.

## The decision

**A step ends in a git commit, and that commit is the handoff.**

Every run already works inside its own checked-out copy of the repository, so version
control is present before anyone asks for it. Use it as the record instead of inventing a
second one.

Eight rules follow.

### 1. Live output is streamed and disposable

While a step runs, its output goes to whoever is watching and is not persisted. Losing it
afterwards costs nothing, because the commit holds the part that mattered.

### 2. The commit message carries the human summary

An ordinary subject and body, written to be read by a person reviewing the branch.

### 3. Structured facts go in commit trailers

Trailers are `Key: value` lines at the bottom of a commit message. This is not a
convention being invented here — git parses them itself:

```
git log -1 <sha> --format='%(trailers:only=true,unfold=true)'
git log -1 <sha> --format='%(trailers:key=Step,valueonly=true)'
git interpret-trailers --trailer 'Step: implement'
```

All three were run against a real commit in this repository on 2026-09-06, on git 2.43.0,
and behave as described.

So structured run data is queryable with git alone: no parser, no sidecar file, no
database. The fields themselves are proposed below and are not settled.

### 4. The next step gets both the tree and the diff

Standing in the working copy tells a step what the code *is*. It does not tell it what
just *changed*. Both matter, and both are one git command away from the previous commit
id. The step is handed both explicitly rather than left to work it out.

### 5. Steps can split into sub-steps, and only the leaves commit

A step that decomposes does no work of its own, so it produces no commit. The steps that
do the work commit. A parent step outputs the diff from where its first child started to
where its last child finished.

**The consequence that makes this work: the recursion is invisible to the next step.** How
a step chose to break itself up is local detail of exactly the same kind as the live
stream. The next step receives one diff either way. The sub-step commits are still there
for anything that wants to look — a reviewer, a failure investigation — but nothing
downstream has to.

Step identifiers are therefore paths: `implement/api-client/error-handling`. History stays
linear; the step structure is a tree encoded inside it.

### 6. Sub-steps run one at a time, in the same working copy

Isolation is per card, not per step. Sub-steps build on each other by definition, so
giving each its own copy would mean merging siblings for no benefit.

Running siblings at the same time is a much larger change than it sounds: it needs
separate working copies and a merge, which reintroduces precisely the reconciliation this
design avoids. Revisit only with evidence that runs are too slow, and treat it as a new
decision rather than a tuning knob.

### 7. A step that fails still commits, marked failed

A failure that leaves nothing behind cannot be examined, retried from, or shown to anyone.
Committing it turns "what should we do about this?" into a question with the evidence
already attached.

### 8. The tool commits; the agent never does

This is the existing rule — *the agent edits files and nothing else* — applied to step
structure. An agent may **propose** breaking a step up. Creating the sub-steps and writing
the commits is deterministic code we wrote. That is what makes the history trustworthy
enough for later steps to build on.

## The commit shape

Proposed, not settled. An example of what the landing code would write:

```
Add board write-back for card #42

Extended the board client to move a card between columns, and wired
it into the landing step.

Run-Id: 7a3f2b91
Step: implement/board-client
Step-Base: 9f3b0cb
Card: alwaysmiddle/KnowledgeNetwork-Code#42
Board-Item: PVTI_kwHOAn99mM4BdoR7
Agent: claude-code 2.1.263
Outcome: succeeded
```

What each is for:

| Trailer | Holds |
| --- | --- |
| `Run-Id` | groups every commit belonging to one run |
| `Step` | the step path — top-level name, then any sub-steps |
| `Step-Base` | the commit the enclosing top-level step began at, so its whole diff is computable from any child |
| `Card` | the issue this run is doing |
| `Board-Item` | the project-board handle needed to move the card |
| `Agent` | which agent and version produced it, for when there is more than one |
| `Outcome` | `succeeded` or `failed` |

**Trailers are not free-form.** Git only recognises a trailer block if it is the last
paragraph and every line in it parses. A stray blank line, or a body paragraph that
happens to look like `Note: something`, breaks the block. The code that writes these
should build them with `git interpret-trailers` rather than string concatenation.

## What this buys

**The branch becomes the run record.** Which steps ran, in what order, what each changed,
which failed, how deep the decomposition went — all of it is `git log` on the branch that
run worked on.

That makes the run store deferred in `MODULES_DESIGN.md` (module 7) less necessary rather
than more: for step history there is nothing left for it to hold. It survives only for
facts that live outside any one branch — that a run exists at all, and where to find it.

This is the same argument that rejected a workflow engine, one level down. GitHub is
already the durable state machine for issue → branch → pull request → merge. Git is
already the durable state machine for what happened inside a branch. Neither needs a
second copy of itself.

**The measurements for size guardrails come free.** Because every step is a commit, how
many pieces a card became, how deep it recursed, how many files each piece touched and how
often it retried are all queries over history rather than a new subsystem.

The order there is **show before you limit**: report what a run actually cost, let people
calibrate against real numbers, and only then write rules. A limit invented today would be
a guess about work nobody has watched yet.

The one exception worth building immediately is a hard cap on recursion depth. That is not
a quality judgement, it is a floor: anything that can subdivide can subdivide forever.

## The cost, honestly

**This is part-two machinery arriving during a part-one MVP.** The MVP as `MVP.md` defines
it is one agent, one step, one commit. None of the recursion is needed for that.

It is written down now anyway, because the alternative is worse. The commit format is the
thing every later step reads. Changing it after real runs exist means either rewriting
history or supporting two formats at once. Deciding the shape early is cheap; retrofitting
it is not.

**The build order does not change.** `MODULES_DESIGN.md` still stands as written. This
record says what the landing step writes when it gets there, not that it should be built
sooner.

## Still open

Deliberately unresolved. Each is a decision not yet made, rather than a detail nobody
thought about:

- **The top-level step vocabulary.** Steps are a fixed set, but which set is undecided.
- **Retry policy.** For now a failed step stops and asks a human, which the failed commit
  makes answerable. Automatic rules should come from watching real failures.
- **Parallel sub-steps.** Ruled out for now under rule 6, revisitable with evidence.
- **Size guardrails beyond the depth cap.** Measure first.
- **The trailer field names**, and which of them are required rather than optional.
- **Whether anything outside the branch indexes runs**, and what minimum it would hold.
