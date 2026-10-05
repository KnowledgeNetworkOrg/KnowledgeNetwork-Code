---
description: Send the design system's tasks to GitHub issues on board 5, and report their progress back to the design system.
---

# /kn-code-sync

You are syncing **Knowledge Network Code** (this repo, `KnowledgeNetworkOrg/KnowledgeNetwork-Code`)
with its design system, the Claude Design project **"KnowledgeNetwork Design System"**. Two jobs,
in this order: send new tasks out as issues, post the design system's comments, then report what
happened to earlier ones.

Source of this file: `guidelines/kn-code-sync.command.md` in the design project. If the copy
there is newer than this one, replace this file with it first and say so.

## Rules

- Write to the design project ONLY under `receipts-kn-code/`. Never edit any other file there.
- In this repo, change ONLY the `design-system/` folder, and only through a pull request: `main`
  is protected, so never push to it. Never touch app code.
- On GitHub, ONLY create issues, add them to board 5, place a NEW issue in the board's
  **Design system** column, create the `design-system` label if it is missing, and post the
  comments listed in a task's `#### Comments to post` (step 3b). Never close, edit, move or re-title an
  existing issue, and never comment anything else: once placed, a card's column is the owner's
  and the app's.
- Never create an issue twice, and never post a comment twice. A task's issue is the one whose
  title starts `[KC-NNN]`; a comment is posted when the issue already has one containing
  `design system comment KC-NNN/N`.
- If a precondition fails, stop before writing anything and print why.

## 0. Preconditions

- `gh auth status` succeeds, with the `repo` and `project` scopes. If `project` is missing,
  stop and tell the owner to run `gh auth refresh -s project`.
- The DesignSync tool is available and can see the project above (`list_projects`).
- `git status` is clean on `main`, and `git pull` has run.

## 1. Read the tasks

Fetch `kn-code-sync.md` from the design project. Under `## TASKS`, each `### KC-NNN — title`
block is a task. It is OPEN when its heading is not struck through (`~~`) and it says
`needs: implementation`.

Inside a task's block, a `#### Comments to post` subsection holds comments for that task's issue,
one `##### Comment N — title` each (struck task or not). A comment is OPEN when its heading is not
struck through. Its text is its blockquote with the leading `> ` removed (a bare `>` line is a
blank line). The subsection is NOT part of the task: leave it out wherever the task is read.

## 2. Copy the files open tasks need — through a pull request

For every open task with no issue yet, AND every open comment not yet posted: each path in its
`files:` that starts `design-system/`
names a design-project file (`design-system/tokens/colors.css` is `tokens/colors.css` there).
Fetch each one and compare it with that path on `main`.

If any differ or are missing, `main` is protected, so open a pull request instead of pushing:

```
git switch -c design-system/sync-<UTC YYYYMMDD-HHMM>
# write the files verbatim
git add design-system && git commit -m "Design system files for KC-NNN, KC-MMM"
git push -u origin HEAD
gh pr create --base main --title "Design system files for KC-NNN, KC-MMM" --label design-system \
  --body "Verbatim copies from the design system, needed by KC-NNN (#issue). Merge this before running those cards."
git switch main
```

If an open pull request from an earlier run already carries the same files (a branch starting
`design-system/sync-` that is not merged), reuse it: do not open a second one. Remember the pull
request's number for step 3.

## 3. Create the missing issues

For each open task:

```
gh issue list -R KnowledgeNetworkOrg/KnowledgeNetwork-Code --state all --search "[KC-NNN] in:title" --json number,title,url
```

If no title starts `[KC-NNN]`, create it:

- title: `[KC-NNN] <task title>`
- label: `design-system`
- body: the task block verbatim (everything under its heading, except a `#### Comments to post`
  subsection), then this footer:

  > Sent by the design system as task KC-NNN. Files under `design-system/` are the design
  > system's own copies: read them, do not edit them. When the work is done, or cannot be done,
  > say so in a comment here. Say whether it is declined (and why), blocked (and on what), or a
  > question for the design system.

  If step 2 opened or reused a pull request for this task's files, put this line FIRST in the
  body:

  > **Do not run this card until #P is merged.** It adds the design-system files this task
  > reads; until then they are not on `main`, and a run would not find them.

Then add it to the board and park it in the **Design system** column:

```
ITEM=$(gh project item-add 5 --owner KnowledgeNetworkOrg --url <issue url> --format json --jq .id)
gh project field-list 5 --owner KnowledgeNetworkOrg --format json     # find the field named "Status" and its option whose name is "Design system" (match case-insensitively)
PROJECT_ID=$(gh project view 5 --owner KnowledgeNetworkOrg --format json --jq .id)
gh project item-edit --id $ITEM --project-id $PROJECT_ID --field-id <Status field id> --single-select-option-id <Design system option id>
```

Look the ids up once per run, not per issue. If no Status option matches "Design system", still
add the issue to the board, leave its column unset, and say so in the summary and the receipt.
Only a NEWLY created issue is placed; never move one that already existed.

## 3b. Post the open comments

For each open comment whose task has an issue (a task without one has its issue created in
step 3 first):

```
gh issue view <issue> -R KnowledgeNetworkOrg/KnowledgeNetwork-Code --json comments --jq '.comments[].body' | grep -c "design system comment KC-NNN/N"
```

If that finds one, it is already posted: skip it. Otherwise post it with
`gh issue comment <issue> -R KnowledgeNetworkOrg/KnowledgeNetwork-Code --body-file <file>`, the
body being the text verbatim, then this footer on its own line:

  > Posted by `/kn-code-sync` as design system comment KC-NNN/N.

If step 2 opened or reused a pull request for this comment's files, put this line FIRST:

  > **The files this comment names arrive in #P. Merge it before acting on this.**

Post to an issue whatever its state or column, and even while a run is working on it. Never
edit or delete a comment once posted; a correction is a new comment number.

## 4. Gather each task's progress

For every task that has an issue (open or struck), collect:

- the issue's state and state reason (`gh issue view N --json state,stateReason,closedAt,comments,url`)
- its board column (`gh project item-list 5 --owner KnowledgeNetworkOrg --format json`, matched
  by issue url)
- pull requests that mention it (`gh pr list --state all --search "KC-NNN" --json number,state,mergedAt,mergeCommit,url`,
  plus any that close `#N`)
- every comment newer than the last receipt

Then give it ONE status:

- **done** — a pull request for it is merged. Give the merge sha.
- **declined** — closed as not planned, or a comment declines it. Quote the reason in a sentence.
- **blocked** — a comment says it is waiting on something. Say on what.
- **question** — the latest comment asks the design system something. Quote it; add
  `needs: answer`.
- **in progress** — a run is working on it, or a pull request is open.
- **untouched** — none of the above.

## 5. Write a receipt, only if something changed

List `receipts-kn-code/` in the design project and read the newest file. If every task's status
and its newest comment are the same as there, and no comment was posted this run, write nothing
and go to step 6.

Otherwise write `receipts-kn-code/<UTC YYYY-MM-DD-HHMM>.md`:

```
# Knowledge Network Code receipt — <UTC date-time>
repo: KnowledgeNetworkOrg/KnowledgeNetwork-Code @ <main sha>
board: KnowledgeNetworkOrg project 5

## KC-NNN — <title>
issue: #N <url>
status: done | declined | blocked | question | in progress | untouched
column: <board column>
pull request: #P <url>, merged <sha> (or "none")
files pull request: #F <url>, open | merged   (only while a task waits on one)
since last receipt: <one or two sentences on what changed; quote any question or reason>
needs: answer   (only for a question)
```

One `##` block per task that has an issue, newest KC id first. Then, if this run posted any
comment or found one already posted that the last receipt did not list:

```
## Comments
- KC-NNN comment N on #N: posted <UTC time> <comment url> | already there
```

## 6. Print a summary

Issues created (with numbers and the column each was placed in), comments posted (task, comment number, issue
and url), the files pull request (number,
and "merge this first"), files copied, the receipt written (or "no changes"), and anything
that stopped you.

## Running it

The owner runs `/kn-code-sync` by hand in Claude Code (decided 2026-10-03: no schedule for now).
It must finish and print the summary without needing anything else typed.
