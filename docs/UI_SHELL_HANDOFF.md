# Handover — how the interface is built, and how it gets wrapped

**Written 2026-09-09.** A bridge document for continuing one conversation: what this
tool's interface is built in, and what puts a window around it. It records two
decisions, the reasoning behind them, what was *not* verified, and the question still
blocking work.

It does not repeat `CLAUDE.md` or the MVP's record at `docs/archive/MVP.md`. Read those
first for what this repository is and what "finished" meant.

## The question that started it

Whether to keep the React interface or move to a .NET one, and how a cross-platform
desktop wrapper fits around a .NET backend.

The concern behind it, stated plainly: Microsoft's interface frameworks have small
adoption and a history of being dropped, and this project needs mature, industry-tested
ground to build on — particularly because the eventual interface wants a canvas with
manipulable nodes, not just forms and lists.

## What was found before deciding

Checked by running commands and reading the code, not by reading documents:

- **The backend is already cross-platform.** No Windows-specific code anywhere in it —
  no drive letters, no hardcoded backslashes, no Windows-only calls. Where it needs a
  folder it asks .NET for the local application data location and lets each operating
  system answer. It would run on macOS or Linux essentially as-is.
- **The interface is already cross-platform**, being a web page.
- **The wrapper is the only piece that is not, and it does not exist yet.** The backend
  does not serve the web page at all today; the two halves meet only through the
  development server. That is why starting the tool takes two terminals — the one thing
  that quietly contradicts the MVP's own phrase *without opening a terminal*.

So there was nothing to undo. The whole question was about what to build next, not
about migrating anything.

## Decision one — the interface stays React

**Not because Blazor is at risk of being dropped.** That fear is misplaced for Blazor
specifically: it ships inside .NET's long-term-supported release, Microsoft uses it
internally, and it has a public roadmap. If the only question were "will this still be
maintained," Blazor would pass.

**The deciding reason is ecosystem, and it does not depend on abandonment at all.**
Every mature graph-and-canvas library — the ones with a decade of use, real performance
work behind them, and a community that has already hit the edge cases — is written in
JavaScript and runs in a browser. Blazor's honest answer to "I want a canvas with
draggable nodes" is to call a JavaScript library from C# across a translation layer.
That means writing the JavaScript anyway, adding a boundary every mouse-drag has to
cross, debugging across a seam where neither side's tools see the whole picture, and
being the only person with that exact combination. A real tax to end up where React
already is.

**Where the Microsoft-churn instinct is earned, and where it over-applies.** It is
earned: Silverlight was pushed as the future and dropped; the main Windows desktop
toolkit has been in slow maintenance for years; the cross-platform mobile framework was
rebuilt under a new name with a rough migration; and its current successor still has no
official Linux support. But the churn is concentrated in Microsoft's *interface*
frameworks. The language, the runtime, the web server, and the process handling that
runs the agents have been stable and are improving. **The instinct fires in the right
place and should not spread behind it.**

Supporting signal, and a strong one: Microsoft's own most demanding interface teams
choose web technology over the house framework. Teams, their code editor, and their
cloud console are all web stacks.

This also matches the workspace. The sibling thesis demo is React, and the workspace
notes already say each project owns its own graph rendering rather than sharing one.

**When the canvas eventually gets built** — it is part three of the vision and still
parked — the mature options are: React Flow for nodes dragged and connected by hand;
Cytoscape for graphs that arrange themselves at scale, veteran of over a decade of
research use; D3 as the substrate underneath everything when nothing off-the-shelf
fits. All run in any browser. **Confirm each is still actively maintained before
committing** — that was not checked.

## Decision two — the wrapper is nothing, then Electron

An earlier version of this conversation ranked Photino above Electron on installed
size. **That was wrong and is retracted.** Size is close to irrelevant for a tool one
person runs on their own machine, and by the project's own stated criterion — mature,
industry-tested, seriously supported — Photino loses badly. It is a small project with
a small community, *more* exposed to the risk feared of Blazor, not less.

**Start with no wrapper.** Have the backend serve the built web page so one command
starts everything and a browser opens it. This is not a framework bet, so the maturity
criterion does not apply — a browser is the most tested surface there is. It is
cross-platform for free, introduces no new technology, and kills the two-terminal
problem.

**Critically, it is also the foundation any wrapper sits on.** Getting the backend to
serve its own page is not throwaway work that gets redone later. That is why the
sequence is safe.

**Add Electron only when a browser tab stops being enough.** Everything fiddly about
shipping a desktop application — automatic updates, code signing, installers for three
operating systems, crash reporting, tray icons, native menus, notifications — is solved
there, documented, and has had thousands of people hit the edge cases first. The
evidence is not disputable: Microsoft's code editor, Slack, Discord, Notion, Obsidian,
Postman, 1Password, Figma's desktop build, and Claude's own desktop app.

**Use plain Electron, not the .NET wrapper around it.** There is a third-party project
that drives Electron from C#, and it is exactly the small-community, intermittently
maintained dependency worth avoiding. The well-trodden shape is Electron in TypeScript
starting the .NET backend as a child process and pointing a window at it. The honest
cost is a small amount of TypeScript not currently written.

**A wrinkle to design for, not to be scared of.** Agent runs are long-lived, so closing
the window must not kill them. This is entirely solved — Slack, Discord and Teams all
keep running with no window open. It is a deliberate decision, not an objection.

**Ruled out:** .NET MAUI, because it has no official Linux support. Tauri, a distant
third — real and well-funded, but if the criterion is maturity then Electron beats it
too, and Tauri costs a third language. It wins only on installed size, which does not
matter here.

## The principle underneath both

**Go where the ecosystem is, for any layer you will write real code against.**

That is what picks React over Blazor and Electron over the smaller shells. It does not
apply to the backend, where .NET's runtime and web server *are* the mature option.

## Not verified — do not repeat these as fact

- **What GitHub Copilot and Codex ship as desktop applications.** The session's web
  search allowance was exhausted before this could be checked. Best current
  understanding: Copilot appears to have no standalone desktop app, living inside
  editors and on the web instead — and the editor it primarily lives in is itself
  Electron. Codex is genuinely unknown. There is a separate consumer product also called
  Copilot from the Microsoft 365 side that shipped a Windows app believed to wrap its own
  web page, but that is a different product. **Neither data point changes the
  conclusion**, which is already carried by the undisputed list above.
- **A possible counterexample worth checking:** ChatGPT's Mac application may be written
  natively in Swift rather than Electron. Moderate confidence only. If true, the lesson
  is that a company shipping to millions of consumers will sometimes pay for native
  polish — which does not transfer to a personal instrument.
- **Whether React Flow, Cytoscape and D3 are still actively maintained.** Not checked.
- **.NET support dates.** See below.

**Checked 2026-09-09, by web search.** Three of the four were wrong or unknown and are
now known; none changes either decision:

- Copilot **does** ship a standalone desktop application, since mid-2026. The guess above
  that it lived only inside editors was out of date.
- ChatGPT's native Mac application was **replaced** in July 2026 by an Electron-based
  Codex desktop application. The possible counterexample points the other way.
- .NET 9 support ends **10 November 2026**, not May; .NET 10 is supported to November
  2028. The housekeeping section below is corrected to match.
- Whether React Flow, Cytoscape and D3 are still actively maintained was **not** checked.

## One piece of housekeeping — done 2026-09-10

**The move to .NET 10 is made.** The pin in `global.json` now reads 10.0.100 with
`latestMinor` roll-forward, and all six projects target `net10.0`. The four
`Microsoft.Extensions.*` libraries moved from 9.0.0 to 10.0.8, matching the runtime
actually installed on this machine rather than the newest published patch. The whole
solution builds with no errors; the orchestration suite passes unchanged — 68 passed,
the same 2 real-agent tests skipped, about two seconds. The application was started and
answered on its real endpoints, including the board endpoint that calls GitHub and
returned the live cards.

Why it was worth doing before building anything new: .NET 9 is a short-term release
whose support ends on 10 November 2026 (the "around May" guessed here earlier was
wrong — corrected 2026-09-09); .NET 10 is the current long-term one, supported to
November 2028. The support dates were confirmed by web search on 2026-09-09.

**One thing the move turned up, worth knowing.** The web project carried a reference to
`Microsoft.AspNetCore.OpenApi` that no source file used — a leftover from the original
project template, still pinned at a version 8 release on a version 9 project. Updated to
its version 10 release it pulled in `Microsoft.OpenApi` 2.0.0, which carries a known
high-severity advisory (GHSA-v5pm-xwqc-g5wc). The reference was **removed** rather than
patched, because nothing called it: the interactive API page comes from Swashbuckle,
which is untouched and was confirmed still working after the move. The solution now
reports no vulnerable packages in any project.

**An unexplained improvement, recorded rather than claimed.** Build warnings fell from
19 to 3. Every warning that disappeared was an "async method without await" notice in
the parked analysers and the analysis harness; the .NET 10 compiler no longer reports
them. No code was edited to achieve that, and the cause was not chased.

## Still open — this is what blocks work

**Re-settled 2026-09-14** by `ADR-004-steps-are-an-editable-list.md`: the first meaning
below — an editable *sequence* — is now in, as one linear list a person edits from fixed
kinds, the same list for every card. The second meaning stays as it was. The line about
conditions further down still holds and is the whole reason this is not a workflow engine.
The paragraph that follows is kept as the record of the position this reversed.

**Settled 2026-09-10.** The stage question is answered in `VISION.md`, in the addendum of
that date, after reading how Orca, Copilot, Codex, Devin and Claude Code each handle a
run that does not know what to do (the evidence is in `LESSONS_FROM_OTHERS.md`). The
five steps stay fixed: no per-card sequence, no per-repository sequence, and the person
is consulted only *before* a run and *after* it, never during. Of the three meanings
below, the first and third are out. The second — editable instructions — remains
configuration and remains the recommendation. The one fixed-point gate still possible,
a pause between *understand* and *change* for the person to approve the plan, is
recorded there and deliberately not scheduled. The rest of this section is kept as the
record of how the question was framed.

**The stage-flexibility question, as it stood before that.** A run has five steps and they are
currently fixed in code. Three meanings of "make them flexible" were put forward:

1. a different *sequence* per card — a documentation card skips the build-and-test step;
2. editable *instructions* per step, changed without rebuilding the tool;
3. different steps per *repository*.

**Recommendation: editable instructions first.** Nearly all the value is there, it
introduces no new concepts, and it is what will want fiddling with once real runs start
going wrong.

**The line that must not be crossed.** A *list* of stages you can edit is
configuration. Stages with conditions, branches, retries and their own saved state is a
workflow engine, which this project rules out permanently — GitHub already runs the
durable state machine. The moment someone says "if check fails, go back to change," the
line has been crossed.

**Card #35, landing a finished run as a pull request, is agreed but deliberately not
started** — it was held so this discussion could finish. It should come *before* the
stage refactor. The reason: landing is the odd step out, performed by the tool rather
than by an agent. Generalising from three identically-shaped agent steps would produce
an abstraction that fights the tool-shaped one. Build the odd one out first, then
generalise from four.

**Proposed order, awaiting agreement:** card #35, then the stage refactor with editable
instructions, then the backend serving its own page, then watching a run live in the
browser (card #33).

## A correction owed to another document

`docs/archive/MVP_HANDOFF.md` is wrong in two places, found 2026-09-08 and not yet fixed. It
says the board holds seven open cards; the live board shows five. It says card #33
absorbed two others and that the originals should not be looked for; both of those were
in fact built and closed as done, and the run screen it says is missing exists.
