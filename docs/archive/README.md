# Archive

Everything in this folder was written for a **different project**.

Until 2026-09-06 this repository was a tool that derived a graph of C# code using
Roslyn, to answer "what did this change touch?". These documents describe that
work: its architecture, its design decisions, its sprint logs, and a file-browser
interface that has since been deleted.

That direction is **parked, not abandoned**. The analysers themselves are still in
the tree and still build. If they ever wake up it will be as tools an agent can
call — "what calls this", "what would this change touch" — not as the pre-built
graph pipeline these documents describe. So even for the parked direction, these
are a record of how the thinking went, not a plan to execute.

**Do not implement from anything in here.** Read it for archaeology: why a
decision was made, what was tried, what went wrong. Then check it against the
code, which is the only thing here that cannot be out of date.

Two files deserve a specific warning:

- `CURRENT_REALITY.md` presents itself as verified status. It is a snapshot from
  2025 and was already stale before the pivot.
- `kn-implementation-roadmap.md` plans a product that is no longer being built.

The current premise lives in the repository README and in `docs/MVP.md`.
