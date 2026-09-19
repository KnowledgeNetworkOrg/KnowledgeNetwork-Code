# Review expansion research — what the evidence says about going beyond `review v1`

Written 2026-09-18. **Reference material, not a decision.** It exists to let the questions in
issue #128 be re-argued later without redoing the reading, in the style of
`docs/LESSONS_FROM_OTHERS.md`.

**The question.** `review v1` is one reviewer, judged against the card, reporting gaps in three
piles, report-only. That is a deliberate floor copied from Anthropic's documented approach. This
document asks what belongs on top of it — and which of those things is not worth having at all on
a one-person instrument.

**The framing this document starts from.** A review is the back end of a spec. The **card** states
what was decided, what must not be touched, and what "done" means. The **plan step** restates the
requirements at the front of the pipeline, and #97 (PR #118, open at the time of writing) makes it
also state `Out of scope:` and `Verify:`. The **Review step** then judges the change against that
material. So "expanding review" is not only "add reviewer features": it is also "make the spec the
reviewer is handed sharper", because a reviewer can only be as precise as the spec it is given.

**Trust note.** Each source below is marked read in full, partially read, or abstract-only. The
papers were opened and read by an AI assistant in this session on 2026-09-18; the quoted figures
were taken from the text, not independently re-verified against the published tables. Products
change monthly, so dates matter; nothing here should be quoted later without re-checking.

| Source | Read depth |
| --- | --- |
| Anthropic, *Claude Code best practices* (docs, fetched 2026-09-18) | full |
| OpenCodeReview, arXiv:2608.09290v1 (2026) | full HTML |
| Adversarial Review, arXiv:2608.18167v1 (2026) | full HTML |
| ContextCRBench, arXiv:2511.07017v2 (2025) | full HTML; large tables partially readable |
| *Beyond More Context*, CBSoft/ISE 2026 (PDF) | full PDF |
| *When More Retrieval Hurts*, arXiv:2511.05302v2 (2026) | full PDF |
| *Improving LLM-Based Go Code Review*, arXiv:2606.01859v1 (2026) | full HTML |
| *Agentic AI for code review at Ericsson*, arXiv:2609.15877v1 (2026) | full HTML |
| RepoReviewer, arXiv:2603.16107v1 (2026) | full HTML (no benchmark) |
| Hydra-Reviewer, FSE 2026 / IEEE TSE 51(12) (2025) | partial — abstracts and excerpts |
| *Agentic Code Review* (SATC 2026), doi:10.1109/satc69565.2026.11542535 | abstract only — paywalled |
| Vendor comparisons, CodeRabbit / Greptile / Cursor Bugbot (2026) | search summaries |

## Where the review sits, and what changes upstream of it

- **The card is the spec.** In this tool it already states the decisions, what must not be touched,
  and the done-when. That is unusual and it is an asset: Anthropic's own advice is that the useful
  spec *"name[s] the files and interfaces involved, state[s] what is out of scope, and end[s] with
  an end-to-end verification step."*
- **The plan step restates the spec at the front.** #97 / PR #118 add `Out of scope:` and `Verify:`
  to the plan. Today's code does not ask for them yet (`AgentPrompts.Understand` in
  `Agents/TaskBrief.cs` asks only for the numbered plan, `Files:` and `Assumptions:`), so the
  front-end change is in flight, not landed.
- **The Review step judges against both.** #98 designs it as a fresh session given the card, the
  plan, the previous step's words and the change, returning `PASS`/`MINOR`/`REVISE` and two lists
  (`Must fix`, `Optional`).
- **A manual `/review-run` skill was considered and refused.** Issue #96 is closed not-planned
  (2026-09-16); the owner's stated reason was that *"a skill hides what context the reviewer was
  given, so there is no sense of control."* This matters for the research: there is **no** existing
  corpus of recorded human real/noise judgements, and any measurement plan has to create its own
  record rather than assume one.

## 1. How many reviewers: the evidence does not favour more agents

- **Adding a second reviewer did not help; changing the *boundary* did.** In *Adversarial Review*,
  on LiveCodeBench, zero-shot, self-refine, single-reviewer and two-reviewers clustered at 75–77%;
  two reviewers was actually the lowest. A five-agent panel (MARS) reached 82%; their
  three-role design (main agent + reviewer + critic) reached 87% (43/57 on the hard subset). The
  gain came from *a critic auditing the review*, not from more parallel voices.
- **OpenCodeReview's win was a filter, not a panel.** Its highest-scoring configuration is one
  subagent per file plus a separate *reflection* step that removes unsupported comments. It
  reports SEM-F1 up to **25.10%** on AACR-Bench (200 PRs, 1,505 expert-verified comments) against
  **11.57%** for the same model under Claude Code, at **5–15× fewer tokens**, and attributes the
  gain to *"system design … more than model choice."*
- **The failure mode is agreement, not too few agents.** *Adversarial Review* names **false
  consensus**: *"when two LLM agents are asked to agree on a joint output, they tend to agree …
  They do not always find the truth."* Their naive reviewer+critic design was the **worst** review
  method they tested (SWE-PRBench F1 **0.457**). It became the best (**0.533**) only when the
  prompts forced each disagreement to be labelled and evidence-cited (`AGREE` /
  `DISAGREE_EVIDENCE: <code citation>` / `DISAGREE_CONCERN: <objection>`).
- **Vendor practice agrees.** Commercial reviewers compete on signal-to-noise, and the quietest
  (Cursor Bugbot) markets itself on *"if Bugbot leaves a comment, it's worth reading."* Comment
  volume is the thing that gets a reviewer muted.

**Reading for this tool:** the three-piles rule is the load-bearing part, not the number of
reviewers. If a second reader is added at all, the evidence says make it a *verifier with a
different information boundary*, not a second opinion of the same kind — and make its disagreement
explicit and evidence-cited rather than conversational.

## 2. Verifying a finding before a person sees it

- **A verifier that sees *less* works better than self-critique.** OpenCodeReview's reflector is
  given **only the diff and the comment list**, deliberately less than the reviewer that had repo
  tools. It is filter-only (it can delete, never generate) and it **fails open** — if its output is
  unparseable, all comments are kept. The paper argues the *information boundary* matters more than
  using a different model. The reviewer already seen, `Must fix` findings get disproved in a second
  pass; that is the same idea, and it is supported.
- **A verifier is the highest-value component in a panel.** The SATC security-review framework
  (abstract only) reports its meta-cognitive critic cut false positives **40%**, improved
  line-number accuracy **67% → 92%**, and lowered hallucination **32% → 18%**; its ablation credits
  the verification layer most.
- **But a verifier can be talked out of a real bug.** In one *Adversarial Review* case study the
  critic raised a manually-verified real concern, the reviewer rebutted with a weak, code-free
  argument, and the critic yielded. The lesson: the verifier's keep/drop rule must be tied to
  evidence (a citation or direct counter-evidence), not to the reviewer's confidence.
- **Verification can also expand scope.** Their protocol sometimes turned a speculative finding
  into edits beyond the issue, and one such patch failed hidden tests. For a card-scoped tool, scope
  discipline has to be an explicit constraint of the same kind.

**Reading for this tool:** the disprove pass is worth keeping and should be evidence-bound; it
should not be allowed to invent work. A verifier that can only *remove* a finding, never add one, is
the conservative shape.

## 3. Context: intent text first, then a little, chosen deliberately

Four independent studies converge:

- **Intent text is the biggest single lever — and it is the card.**
  ContextCRBench (67,910 entries, 8 models) measured hunk-level quality estimation: adding the
  issue description raised closed-model F1 `36.08 → 57.66`, the PR description `→ 62.12`, both
  `→ 64.37`; surrounding code alone gave `→ 51.76`. This is the empirical case for handing the
  reviewer the card's intent, out-of-scope and done-when text rather than only the diff.
- **More context is not monotonically better.** The same benchmark found that for **open-source**
  models, adding the issue description *degraded* line-level defect localization (`20.05 → 19.84`).
- **A repository dump and free tool access hurt.** *Beyond More Context* (144 PRs, one model)
  found extra repository context lowered merge-decision F1 (`52.90 → 39.02` without benchmark
  context) and agentic tool access did not beat the benchmark context either; both raised latency.
  Its conclusion: *"effective context use … depends less on simply providing additional information
  and more on its relevance."*
- **Retrieval has an optimum at one.** *When More Retrieval Hurts* found top-1 retrieved example
  best (`12.32` BLEU-4), with top-3 (`11.76`) and top-5 (`10.81`) worse, because examples encode
  *"critique direction and writing preferences"* and conflict under a limited budget.
- **Selective beats exhaustive.** The Go study (1,438 instances) found a curated neighbour +
  one similar-change context best (`+3.76` pp over no context), while adding a *third* context type
  made it worse; randomly chosen context at the same budget gave only `+1.21` pp.

**Reading for this tool:** the card and plan are the intent context to add confidently. Code and
repository context should be added sparingly, tied to the change, and never as an open-ended
retrieval or a general repo dump. One well-chosen supplement, not a pile.

## 4. Breadth: specialist dimensions find more, but the head-to-head was never run

- **Breadth is real in the field.** The Ericsson industrial study (7 commits, 4 projects, 206
  findings, 5 developer validators) found **96%** of issues correct, **~69%** medium-or-high, and
  reported that *"a review targeting a single dimension would have covered at most about a third of
  what was reported."* Hydra-Reviewer (18 prompt-simulated dimension agents) covered **7.8
  dimensions per change** on average.
- **But no source cleanly compared "N specialist agents" with "one reviewer given N role prompts."**
  Ericsson ran no ablation or alternative-design comparison and is Python-only, single-company,
  one model. Hydra's "agents" are prompts on one LLM. SATC's ablation removed the critic, not the
  panel. RepoReviewer reports no benchmark at all.
- **Breadth needs a filter to be usable.** Hydra had to add a summariser, a five-category comment
  filter and a ranker before pooled agent output was usable; the panel costs about `$0.018` and
  `62.63 s` per change.

**Reading for this tool:** the cheap, supported version is one reviewer driven by several role
prompts (correctness, tests, scope) plus one verifier — not several separate processes. Add a
genuinely separate specialist only where a measured miss justifies it. No evidence supports paying
for a panel up front.

## 5. Determinism, and signals the tool already owns

- **Constraining the agent beat freeing it.** OpenCodeReview's wins came from rule-guided file
  dispatch, a curated bounded tool set with no general shell, and file-level parallelism. It
  reports higher quality *and* 5–15× fewer tokens than an unconstrained agent. The agent is already
  denied git and GitHub here, so this is a design it already leans toward.
- **Some checks are deterministic and should not be a model's job.** The build/test verdict
  (#101) is the obvious one: the tool should decide pass/fail from recorded output, not the agent's
  word. Static analysis, clash detection between two branches, and "does this change reach X" are
  candidates for signals handed *to* a reviewer rather than rediscovered by it.
- **The parked Roslyn analysers are the likely home of "what does this change reach", and they stay
  parked.** `CLAUDE.md` requires waking them to be a separate, stated decision. This document does
  not wake them and does not design toward part three.

## 6. Cost on one machine

Every expansion is paid in tokens and wall-clock, and this instrument is one person, one machine,
with local models as the eventual destination.

- OpenCodeReview: **5–15× fewer tokens** than an unconstrained agent while scoring higher.
- Adversarial Review: on-par quality win, but **~4.5× the tokens of zero-shot**.
- Hydra panel: `$0.018` and `62.63 s` per change.
- *Beyond More Context*: repository-aware strategies added **8–27% latency** and scored worse.

**Reading:** the evidence mildly favours the *cheap* direction — constrain and filter rather than
add agents and context. That is also the direction a one-machine tool can afford.

## 7. Measuring it, since expansion should not be vibes

- **External benchmarks measure comment-similarity, not correctness or usefulness**, and several
  are judge-scored. AACR-Bench (200 PRs, 1,505 expert-verified comments, semantic F1) and
  SWE-PRBench (100 PRs, GPT-5.2 judge agreeing with humans at Cohen's κ = 0.75) are the most
  usable; ContextCRBench is the context study. None measures "did this change satisfy the card."
- **This tool has a measurement asset no vendor has: the card.** It states the done-when and the
  out-of-scope, so a review finding can be labelled against a written spec rather than general
  taste. But **the manual record does not exist yet** (#96 was refused), so a corpus has to be
  created.
- **Cheapest honest harness:** record, per Review step, the verdict, each `Must fix` finding, and
  the owner's later real / noise / not-sure call when they read the pull request. That is a small
  labelled set tied to a spec, and it is enough to compare two review configurations before
  trusting either.

## What this means for this tool

Ordered by evidence and by cost, not by ambition:

1. **Sharpen the spec before adding reviewers.** Land #97/#118 so the plan states `Out of scope:`
   and `Verify:`, and make sure the Review step is handed the card *and* those lines. This is the
   single largest documented gain (intent context) and it costs almost nothing.
2. **Keep one reviewer; make the `Must fix` disprove pass follow rule 3's spirit** — evidence-bound,
   filter-only, fails open, and unable to add work.
3. **Do not add a panel.** If a second reader is ever added, make it a verifier with a different
   information boundary and forced, labelled disagreement, and only after a measured miss.
4. **Add context selectively, never as open retrieval.** The card/plan goes in whole; code context
   is tied to the change and capped; no general repository dump.
5. **Move the build/test verdict to deterministic code (#101)** and treat other deterministic
   signals as inputs to the reviewer rather than model work.
6. **Record the owner's real/noise call per finding** so any future expansion is measured against a
   spec, not against taste.

## What would change this

- A measured, local **false-negative** miss — a real defect the single reviewer and verifier both
  passed — would justify a specialist or a second boundary, but only that.
- Evidence that OpenCodeReview's *precision* result does not transfer to card-against-change
  review (their metric scores comment agreement with humans, which is not the same task).
- A working local model whose behaviour differs from the hosted models these studies used; almost
  all of the context results above were measured on hosted frontier models.
- A cheap way to measure on this tool's own runs, which would let the recommendations be tested
  rather than copied.

## Not covered

How far a reviewer's view reaches beyond its own card — cross-cutting problems and an architecture
agent — is issue #81's spike, not this document. Showing findings in the pull request and the
review-rounds setting are #100 and #102. Nothing here builds a reviewer.
