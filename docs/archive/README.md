# Archive

Documents written for a direction or a phase this project has moved past. **Do not
implement from anything in here.** Read it for archaeology: why a decision was made, what
was tried, what went wrong. Then check it against the code, which is the only thing here
that cannot be out of date.

Most of it is the old direction; three files are a finished phase of the current one.

## The old direction

Written for a **different project**.

Until 2026-09-06 this repository was a tool that derived a graph of C# code using
Roslyn, to answer "what did this change touch?". These documents describe that
work: its architecture, its design decisions, its sprint logs, and a file-browser
interface that has since been deleted.

That direction is **parked, not abandoned**. The analysers themselves are still in
the tree and still build. If they ever wake up it will be as tools an agent can
call — "what calls this", "what would this change touch" — not as the pre-built
graph pipeline these documents describe. So even for the parked direction, these
are a record of how the thinking went, not a plan to execute.

Two files deserve a specific warning:

- `CURRENT_REALITY.md` presents itself as verified status. It is a snapshot from
  2025 and was already stale before the pivot.
- `kn-implementation-roadmap.md` plans a product that is no longer being built.

## The completed MVP

Three documents here are the exception — they were written for **this** project, not the
old one. `MVP.md` defined the first part of the premise — the "MVP" — and tracked it to
completion, the last gap closing on 2026-09-11. `MVP_HANDOFF.md` and `MODULES_DESIGN.md`
were its bridge and design notes, saying where the build stood and how the pieces were
shaped. They sit here because that phase is over and it is no longer the boundary the tool
is judged against; they are the record of what "self-sufficient" meant and what was built
to meet it. Read `docs/VISION.md` for the premise; read the board for current work.

## The current direction

The premise lives in `docs/VISION.md`; the repository `README.md` says how to run the
tool; `CLAUDE.md` orients a coding agent.
