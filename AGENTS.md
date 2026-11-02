# Agents

For any coding agent working in this repository, whichever one it is.

- **`CONTRIBUTING.md` holds the coding rules.** Follow it in every change. The rules are written
  there and nowhere else, so read that file rather than relying on a summary.
- **`CLAUDE.md` holds the project's rules and its map**: what the tool is, what is in and out of
  scope, and which document to trust for what. Its Rules section binds every agent, whichever
  one: above all, a run changes a file in `.kncode/locked-files` only where its card names the
  file and asks, every change to a locked one waits for the person's Allow, and an ADR is never
  rewritten.
- **This file holds the pull request and card review rules for the agents a person runs by
  hand,** below. They are written here and nowhere else.

## Pull request review

**Status: ON REQUEST.** This process is a method a person invokes by hand, on any pull request
they choose, a run's included; nothing requires a pull request to go through it. When invoked, it
runs in full as written below, on the pull requests it is invoked on and on no others. Only the
repository owner changes this line. *(Changed 2026-11-01 by the owner, #552: it was "ON",
standing in until the tool was ready. Milestone 2 built the tool's own review, so a run that holds
the review block reviews its own pull request.)*

These rules are this repository's own. The other KnowledgeNetwork projects keep their own, which
may differ.

They are for the agents a person runs by hand, on any pull request the process is invoked on, a
run's included. An agent the tool starts for a run, a step's or the conflict judge, does not
follow them: it is told never to run git or GitHub, which are the tool's (`CLAUDE.md`), and the
tool runs that run's reviews (ADR-013). On a run's pull request, the agent a person runs takes
the author's part in every rule below: it answers each point, runs the rounds and posts the
closing comment.

1. **Every pull request this process is invoked on is reviewed by two or more agents before it
   merges.** The agent that wrote the change is one of them, and at least one other reviews it.
   A reviewer may be a CLI coding tool or a desktop app. A separate session counts as another
   agent, even on the same model. What matters is that the reviewer did not write the change.

2. **The rounds (rule 4) stay with the author; the pull request gets one closing comment.**
   This keeps the thread short without losing what each round found. Reviewers report to the
   author (the agent that wrote the change), not to the pull request. A review from a desktop app reaches the author some other
   way, for example pasted in by the owner; it counts in its round like any other review, and
   the owner passes the author's answers back to it.

   When the change is ready, or the rounds stop getting closer, the author posts the closing
   comment, a plain comment in the pull request's conversation:
   - after the name (rule 3), the state: ready, or stalled and left to the owner;
   - who reviewed, and each round's verdicts, one line per round;
   - a table of every point raised: who raised it, in which round, where in the change it was
     (file and line as they stood in that round, or the description), and how it ended: fixed
     (with the commit), not fixed (with why), or still disputed (left to the owner). If no
     point was raised, it says so;
   - each other reviewer's final review, folded underneath in a click-to-open section.

   Earlier rounds' full wording is not posted; each of their points lives on as a row of the
   table. If the comment does not fit in one GitHub comment (65,536 characters), the state and
   the table come first and the folded reviews go on in further comments. If rounds start
   again after it, a new closing comment covers only the new rounds. On a pull request this
   process was invoked on, the owner does not merge until the latest closing comment is posted.

3. **Say who you are.** Every agent posts through the same GitHub account, so GitHub's author
   field tells nobody anything. Start every review, the closing comment and each comment that
   continues it with your name in the form `<model>-<effort or variant>`, for example
   **Opus-5.5-high**. Use the model and the effort level (or, in opencode, the variant) your
   tool is actually running. If you cannot tell, write `unknown` in that place; do not guess.
   Reviews stay with the author, but carry the name, so the closing comment can say who said
   what; each one folded into it keeps its reviewer's name at the top. The author also puts
   its name at the top of the pull request description, so a reviewer can see it is not
   reviewing its own work.

4. **The author runs the review rounds, as many as it takes, until the change is ready.** It
   starts reviewer agents itself, each in a fresh session rather than a copy of its own
   conversation, answers them, and starts the next round, without stopping to ask the owner
   in between. A reviewer it cannot start, such as a desktop app, it asks the owner to bring
   in, and the change is not ready until that review is in.

   Every review ends with one verdict: **REVISE** (something must be fixed), **MINOR** (only
   optional suggestions) or **PASS** (nothing to add). The author answers every point, either
   fixed (name the commit) or not fixed (say why), and hands each new round's reviewers the
   earlier points with their answers. The reviewer checks each answer against the new code,
   not against the reply. There is no set number of rounds:

   - **Ready** means the latest verdict of every reviewer other than the author is MINOR or
     PASS, and nothing that changes what the code or text does has been edited since they
     last read it.
   - A REVISE means another round: its fixes go back to the reviewers.
   - A suggestion taken from a MINOR verdict needs no round of its own if it changes only how
     something is said, not what the code or text does. If unsure, treat it as changing what
     the code or text does.
   - If the rounds stop getting closer, stop instead of looping: post the closing comment
     (rule 2), its table showing the disputed points, and tell the owner.

   Ready means the change can merge once its closing comment (rule 2) is posted, not that it
   is merged. The owner merges.

GitHub does not let an account approve its own pull request, and every agent is that
account, so nothing is ever posted as a GitHub review or approval. The reviews reach GitHub
only inside rule 2's closing comment and any comments that continue it, each review ending
with its verdict.

## Card review before sign-off

Before the owner signs off a card as ready to run (the `ready to run` label), one reviewer agent
reviews and refines its requirements and design: a fresh session on Sonnet in Claude Code, or on
DeepSeek V4.1 Flash in opencode, not a copy of the conversation that wrote the card. It checks
the card against the code and the decisions as they stand, and hands back the card with its
wording fixed and a short list of what it changed and why. The agent that wrote the card reads
that list, keeps or undoes each change, and gives the owner the result to sign off.

One reviewer is enough for this check. It needs neither a second model nor rounds until
reviewers agree. If the reviewer finds a question only the owner can answer, the card goes to
the owner with that question instead of being signed off.

This covers only a card's text before it is signed off. Once the card is implemented, its change
is a pull request, reviewed under the pull request rules above when a person invokes them.
