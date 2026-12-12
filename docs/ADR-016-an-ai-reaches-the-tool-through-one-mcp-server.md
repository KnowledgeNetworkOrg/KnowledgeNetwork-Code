# ADR-016 — An AI reaches the tool through one MCP server, and the tool's own chat runs on the person's agents

Drafted 2026-12-05 from a design conversation with the owner (epic #818, which grew out of the
parked note #300), and revised the same day after three reviewers read it for unclear wording.
Status: **accepted by the owner merging the pull request that adds it (#819).** No work card is
written under epic #818 before that; the stages are named under *What it changes in the cards*.

Words used here:

- An **AI** is a language model a person is talking to.
- The **MCP server** is the single address an AI uses to call the tool (§2). MCP is the standard
  way an AI is given tools. The tool is the server and an AI connects to it; the tool is not an
  add-on to anybody else's application.
- The **chat** is the conversation window the tool draws itself (§5).
- A **chat agent** is Claude Code or opencode started by the tool, out of sight, as the engine of
  that chat.
- An **outside AI application** is any program the person runs themselves and connects to the MCP
  server, Claude Code and opencode included.
- An **effort** is a named group of conversations (§6). It is not the reasoning level that ADR-012
  calls a model's effort.
- The **forge** is the site that holds the cards and pull requests, GitHub today.
- A **working copy** is the folder where a run does its work.

This record **narrows**:

- `VISION.md`, addendum of 2026-09-11, the phrase *watched from a picture rather than a
  transcript*: the picture stays, and an AI is given the means to change which picture is on the
  screen (§4). A conversation is added beside the picture. Whether the chat later becomes the main
  screen is not decided here; the owner said on 2026-10-06 (#300) that they would not mind;
- `ADR-012-connectors-not-a-host.md` §2, *An agent connector uses only*: a second use is added to
  that list, holding a conversation (§5);
- ADR-012 §2, *A connector's live output is shown, not translated*: for the chat, the tool reads
  four things out of an agent's output: the reply text, the sign that the reply has ended, what it
  spent, and the session's name, used to continue it. It still reads no tool calls and no
  thinking, and still decides nothing from the reply (§5);
- `VISION.md`, 2026-09-10, *The guard against a new notation becoming a discipline*: every picture
  is generated from the code when asked for, and drawn to answer "should I accept this change".
  That is kept in full for pictures of the code. This record adds pictures of what the tool itself
  holds: runs, steps, cards, spending (§4). Those need not answer that one question, but each is
  drawn from the tool's own data when asked for, and none is kept by hand. General pictures of a
  codebase stay parked.

It **adds a rule beside** `ADR-010-decisions-are-button-presses.md`. ADR-010 has an agent press
buttons that deliver its own decisions to the tool, and says a press is an answer to the tool,
never an action on the repository, the forge or the machine. That is unchanged. This record adds a
different kind of call, one that asks for a real action such as a merge. An AI may only propose
those; the person's own press makes them happen (§3). It follows ADR-010's addendum of 2026-10-13,
where a locked file waits for a person's Allow.

It **keeps**:

- the tool owns no accounts and no keys, and each person runs their own copy (ADR-012 §1). The
  chat runs on the person's own agents and models (§5). ADR-012 §1 also says the tool never
  authenticates anyone and never stores a password, token or key; that is about people and about
  sign-ins to other services. The MCP server's secrets (§2) are the tool's own. Each names a
  conversation or a program on this computer, not a person, opens only the MCP server, and signs
  in to nothing;
- the tool never calls a model's API itself (ADR-012 §7);
- the tool never writes into a person's agent setup (ADR-010, addendum of 2026-10-12). A person
  connects an outside AI application to the MCP server themselves (§2);
- no machine answers a run's question (`VISION.md`, addenda of 2026-09-10 and 2026-09-24). The
  chat answers the person who typed, and never sends text into a run by itself. An AI may draft
  the words of an answer to a pause, which is new here; only the person's press answers. They read
  the words, may change them, and the answer is theirs when they press (§3). A person putting a
  question to an agent that is waiting in a run is a different feature (#151), not decided here.

## In short

- **One set of commands in the backend**, in three groups: Read, Show, Act. A fourth, small group,
  Keep, covers records that exist only because an AI is being talked to.
- **One MCP server** is how an AI calls them. It is reached only with a secret the tool gives out.
- **Read is built first, Act last.** Read and Show run when called. Every Act command called
  through the MCP server waits for the person to press a confirm button the tool itself draws.
- **Pictures are drawn by the tool's own panels.** The AI names a view, or names a chart kind and
  a result the tool holds; it never sends page code.
- **Large results stay in the tool.** The AI is handed a short summary of the result, called a
  receipt, and refers to the result by name.
- **The chat window is the tool's own. The engine behind it is the person's agents**, run hidden
  with the MCP server as their only tool. Whether both agents can be run that way is not yet
  tested; a trial comes before any chat screen.
- **A conversation is a record the tool keeps**, belonging to an effort, leaving short findings
  that a later conversation reads.
- **The tool keeps only conversations held in its own chat**, on this computer, and never reads an
  agent's own history.

## The problem

Run `9550a9dd` on card #288 paused, and the owner could not tell why without opening a Claude Code
session outside the tool to gather the facts by hand. The tool knew everything needed to answer;
nothing could ask it.

The longer aim, stated by the owner on 2026-12-05, is an AI that drives the tool to show different
visualisations, over large codebases and pictures that take several rounds of questions to build.
Different views will need different conversations, and those conversations need to flow into a
final one, without the person having to remember which window each happened in. This record covers
that aim for what the tool holds about runs and cards. Pictures of the code itself are left for a
later record (see *Still open*).

## The decision

### 1. One set of commands, in three groups and a small fourth

The commands live in the backend, the part of the tool that runs behind the page. They are built
as web addresses on the outside, services behind them and the core logic underneath.

- **Read**: runs, steps, cards, why a run is paused, and what the tool has kept for the AI: held
  results, offered to every caller, and findings and earlier conversations, offered to chat agents
  only (§6). Changes no run, card or screen.
- **Show**: put a view on the person's screen, and report what the person is looking at now.
  Changes only what is on the screen.
- **Act**: answer a pause, start a run, merge. Changes a run, a card or the forge.

Read and Act are expected to reuse web calls the page already makes; that is confirmed card by
card, not assumed. Show is new: the page has to tell the backend which view it is showing, and
accept a request to change it. With several tabs open, the one the person used last counts.

*(Changed 2026-12-06 by the owner, #821: Read and Act reuse the services underneath the page's
web calls, not the web calls themselves. The MCP server and the page's web addresses sit side by
side over one catalogue of commands in the backend, and the MCP server does not call the tool's
own web addresses.)*

The MCP server, a command-line mode and the chat can do nothing to runs, cards or the screen
except through these commands. None of them gets a private way in.

A fourth group, **Keep**, covers the records that exist only because an AI is being talked to:
findings (§6), held results (§7) and proposals waiting for a press (§3). Keep commands change
those records and nothing else, so they run when called, with no press. Anything that changes a
run, a card or the forge is Act. An Act call through the MCP server goes only as far as recording
its proposal; the action itself needs the press (§3).

### 2. One MCP server is how an AI calls them

The MCP server is one more web address on the backend, with a list an AI can read that names each
command and what to fill in. The per-step button server (ADR-010 §2) is the precedent. The MCP
server is a third kind of surface, one that receives calls, beside ADR-012 §2's two kinds of
connector, which make them. It does not change either.

**The MCP server is reached only with a secret the tool gives out.** A call without one is
refused.

- Each chat agent (§5) gets its own secret, tied to its conversation, so every call it makes is
  recorded against that conversation. The secret ends when the conversation is closed (§6), and a
  conversation continued later gets a new one.
- An outside AI application gets a secret the person copies into it by hand, and it lasts until
  the person withdraws it. Its calls are recorded against that secret. The tool never edits that
  application's settings.

The MCP server was chosen over a command-line mode as the first form because:

- a call is filled in as named fields, so it cannot fail on how a shell quotes text, which matters
  on Windows;
- an AI application can permit or refuse each command separately;
- an agent may be able to run with the MCP server as its only tool, with no shell at all. That is
  what §5 relies on and what the trial in §8 tests.

A command-line mode may be added later for a person who wants to type the commands. It would call
the same web addresses, and a person typing a command there is the person acting.

An AI is not meant to call the web addresses directly from a shell: there is no list to read, it
needs an open shell, and permission is all or nothing. Nothing is built to support that route.

### 3. Read is built first, Act last, and every Act command is the person's press

Build order: the MCP server offers Read commands first, then Show, then Act, one Act command at a
time. Each Act command does what one button in the tool already does. An action with no button is
given its button first.

**No Act command runs because an AI called it through the MCP server.** The call creates a
proposal, and the tool shows it to the person on its own screen with the exact details: which run,
which card, which words. It happens only when the person presses the tool's own Confirm button for
that proposal.

- A press confirms one proposal, once. A proposal that is not pressed lapses when its conversation
  is closed or the tool restarts. One from an outside AI application lapses when the tool restarts
  or its secret is withdrawn.
- The person may change the words of a proposed answer before pressing.
- A Show command never replaces a screen on which a proposal is waiting.
- Words typed in a chat never count as a press, and neither does anything an AI writes that looks
  like a button.
- There is no "always allow" for an Act command.
- This holds for an outside AI application too. Its own permission prompt is not the press; the
  press is on the tool's screen.

Read, Show and Keep commands run when called, with no press.

**This protects calls made through the MCP server, and only those.** The page's own web addresses
carry no secret (ADR-012 §1: the tool does not sign a person in). An outside AI application that
can also run shell commands on this computer could call them as the page does, with no proposal
and no press. This record does not close that; such an application's own permission prompts are
what stand in the way. A chat agent has no shell (§5), so it cannot.

Text an AI has read, such as a card or a code comment, may try to instruct it. The press, drawn by
the tool and showing the tool's own record of what was asked, is what contains that.

### 4. Pictures are drawn by the tool

What an AI may send to change the screen, in the order it is built:

1. **Pick a view from the catalogue.** Every built-in view gets a name and a fixed list of options
   that can be set on it, so it can be opened by a link or by a Show command. The catalogue is one
   list in the code. This is the foundation for the rest.
2. **Describe a picture.** The AI names one of a fixed list of chart kinds and the name of a
   result the tool holds (§7). The tool draws it with its own components. The AI does not supply
   the data itself, and anything outside the fixed list is refused.

An AI never sends anything the page would run or lay out: no page code, no styling, no free-form
chart language.

### 5. The chat window is the tool's own, and its engine is the person's agents

Once the MCP server exists, a conversation can be held in any AI application that can connect to a
local MCP address, Claude Code and opencode among them. The tool does not keep those conversations
(§6).

Inside the tool, the chat is a window the tool draws itself. The engine behind it is an agent
connector (ADR-012 §2): Claude Code or opencode, run hidden. The tool builds no agent of its own.

**The agent is run locked to the MCP server.** Locked means all of:

- the only tools the agent has are the MCP server's commands: no shell, no reading or editing
  files, no web, no sub-agents;
- it loads no plugins, skills, memory or other tool servers, and none of a repository's own
  instructions or settings;
- it runs in a folder of its own, not in a project's working copy, with at least the isolation
  from the person's setup that a run has (ADR-010 §6). ADR-010's *Still open* lists what an agent
  still loads there.

Whether Claude Code and opencode can each be run this way has not been tested. It is the first
thing the trial in §8 checks. The first bullet is the hard line: an agent whose tools cannot be
cut down to exactly the MCP server's commands is not offered as a chat engine. Anything an agent
still loads against the other two bullets is written down by the trial, and the owner decides
whether it rules that agent out.

This adds a second use to what an agent connector depends on:

- how to start a conversation with a model, send a message to it, and continue it later;
- from the agent's output, four things: the reply as text, as it is written; the sign that it has
  ended; what it reports spending, including how much was read at the provider's lower price for
  repeated text (ADR-011 §6 already records that figure for steps); and the session's name, which
  is handed back to continue it.

The chat uses only those four things from an agent's output and drops the rest. The reply is shown
as the agent wrote it. What the AI did during a turn is shown from the calls that arrived at the
MCP server under that conversation's secrets, which is the tool's own record. A change to an
agent's output format can then break how a reply is displayed, never what the tool believes
happened. The contract test for each connector grows to cover this second use.

Two other forms were considered and not taken:

- **A real terminal embedded in the page**, running the agent's own screen. What is said in a
  terminal reaches the tool only as unstructured screen text, so the tool could not reliably tie
  conversations to views, pass findings between them (§6), or show history and cost.
- **A harness of the tool's own**, calling the model providers directly. The tool would hold keys,
  against ADR-012 §1, and would be the second agent ADR-012 §7 rules out. Use would be billed by
  the token instead of under the subscriptions the agents are expected to run on. The tool would
  carry the security work the vendors now carry. We do not expect it to be cheaper.

### 6. A conversation is a record the tool keeps

- **An effort is a named group of conversations.** The person creates one by naming it. A
  conversation started without one joins the effort of the card it was started on, which is made
  the first time and named after the card. Started with no card, it gets an effort of its own that
  the person can rename. A conversation belongs to one effort, and the person can move it. The
  tool does not guess what a person is working on by reading everything.
- **A conversation remembers where it was started**: the card, and from stage 3 the view. Coming
  back to that card or view shows its conversations.
- **A conversation is open, closed or deleted.** It is open while the person has it open in the
  chat. Closing it ends its secret, lapses its proposals and drops its held results; the stored
  messages and findings stay, and the person can continue it later. A restart of the tool closes
  every open conversation, without the last message described below. Deleting a conversation
  closes it the same way if it is open, then removes the record.
- **A conversation leaves findings**: a few lines saying what was learned. The AI writes them, by
  calling a Keep command, in two cases only: when the person asks in the chat, and in one last
  message the tool sends when the person closes a conversation, which is one more paid turn. The
  tool's fixed text in the opening (§8) says so, and tells the AI not to write findings at other
  times. The person can edit or delete them. They are stored as written and shown to the person.
  Findings are words an AI wrote, perhaps after reading a card or a code comment, so a later
  conversation treats them as it treats any text it reads: nothing in them can cause an action
  without the person's press.
- **A later conversation in the same effort is given the findings of the others.** The tool puts
  them in its first message, after the opening. The AI calls a Read command only to open a whole
  earlier conversation, when it needs the detail. A final conversation that draws the others
  together is an ordinary conversation in that effort.
- **Efforts and findings exist only for the tool's own chat.** An outside AI application cannot
  write or read them, or read the tool's stored conversations. If the tool's own chat is never
  built (*If the trial goes badly*), neither are they.
- **The tool keeps only conversations held in its own chat.** They are stored in the tool's own
  data on this computer and are never sent to the forge. The words go to the model provider the
  person already uses.
- **The agent keeps its own copy too.** Continuing a conversation relies on the agent's own
  session history, as a run does. The tool never opens those files, which also hold sessions that
  have nothing to do with it. Deleting a conversation removes the tool's copy and its findings;
  the agent's copy is outside the tool and stays. If an agent can no longer continue a session,
  the tool starts a new one and gives it the conversation's findings, or its stored messages if no
  findings were written.

### 7. Large results stay in the tool

When a Read command's answer is too large to hand over whole, the tool keeps it and gives the AI a
receipt: a name the tool makes up, how many items there are, which kind of thing they are, and the
first few. The AI asks for more of a result, or asks the tool to draw it (§4), by that name. The
data then goes from the tool to the screen without passing through the AI.

A held result belongs to the secret that asked for it (§2). For a chat agent that is its
conversation, and the result is dropped when the conversation is closed. For an outside AI
application, which has no conversation in the tool, the result is dropped when the tool closes or
the secret is withdrawn. How large is "too large", and how many items a receipt shows, are set in
the first card that builds this.

### 8. Cost is designed for, and a trial comes before the window is built

A model provider charges less to re-read text it has seen a short time ago. For Anthropic's models
the repeat price was about a tenth of the usual one when this was written. How much less, and for
how long, differs by provider, and the trial measures it. The **opening** is the fixed part an
agent sends first: the agent's built-in instructions, a short fixed text of the tool's own saying
what the chat is for and when to write findings, and the MCP server's list of commands. Anything
about a card or view, and an effort's earlier findings, are sent after it.

To keep most of what is sent at the lower price:

- a message in an existing conversation continues the agent's existing session. A fresh one is
  started only when that session can no longer be continued (§6);
- the opening is the same for every conversation, as far as the tool controls it, and anything
  about the card or view comes after it;
- the agent is given no tools other than the MCP server's commands, which keeps the opening short.

**Before any chat screen is built, a trial runs on both agents** and writes its results into an
addendum to this record. It checks, for each agent:

- **Locked.** Asked to run a shell command, read a file and edit a file, the agent cannot, and the
  tools it reports are exactly the MCP server's commands. What it still loads of plugins, skills,
  memory and instructions is written down.
- **Cost.** What a first message, a follow-up a few minutes later, a conversation continued after
  a long gap, and a second conversation with the same opening each cost, and how much of each was
  read at the lower price.
- **Terms.** Whether each provider's terms allow the person's sign-in to drive the agent this way
  (ADR-012, *What it costs*, asks the same of unattended runs).

No pass mark for cost is fixed in advance. The owner reads the numbers and decides.

## What it costs, honestly

- **The tool draws a chat.** Messages, text arriving as it is written, and the calls the AI made
  at the MCP server are screen work the tool now owns.
- **The tool stays a user of each agent's launch commands**, for a second purpose. An agent's new
  release can break the chat as it can break a run; the contract tests are what catch it.
- **The agent's own terminal features are not available in the chat**: its built-in commands and
  its own layout.
- **The tool stores conversation text.** It is on the person's own computer and deletable, but it
  is new stored data, and the agent holds a second copy the tool does not manage.
- **Nothing in §5 or §8 has been tried.** Whether both agents can be locked to the MCP server,
  whether the lower price carries across separate conversations with the same opening, and whether
  the agents' subscriptions cover this use, are what the trial is for.

## If the trial goes badly

The owner decides, on the trial's numbers.

- **New conversations cost too much even with §8.** Fewer, longer conversations: each effort,
  whether the person named it or the tool made it from a card, has one long conversation in place
  of several. §6's findings are then needed less, and its "remembers where it was started" becomes
  a list of places.
- **One agent cannot be locked to the MCP server, or its provider's terms do not allow this use.**
  Only the other is offered as a chat engine.
- **Neither can.** The tool's own chat is not built, and conversations stay in outside AI
  applications. A direct-to-model engine behind the same window is not taken by this record; it
  would need a record of its own, since it reverses ADR-012 §1 on keys and §7 on calling a model
  directly.

## Still open

- Whether an AI in the chat may also read files in a project's working copy, as a loosening of
  "locked". Until decided, it may not.
- Who picks Claude Code or opencode for a conversation, and which model a new conversation uses.
  Needed before stage 2.
- Whether hidden chat agents count against the runs-at-once limit (ADR-012 §5).
- Whether a conversation's spending is recorded anywhere beyond the chat itself, as a step's is
  (ADR-011 §6).
- Whether the "Explain this pause" button, where the tool works out the facts and the AI only
  words them, belongs to epic #818 or stands alone.
- Pictures of and questions about the code itself, as distinct from runs and cards: a later
  record. The code-analysis work is parked, and this record does not unpark it.
- Whether the parked note #300 is closed as folded into epic #818.

## What it changes in the cards

Epic #818 carries the stages. The cards are written after this record is accepted. Each stage is
reached when its test holds.

1. **The MCP server with Read commands, its secret, and §7.** Reached when an outside AI
   application, using only the MCP server, is given the facts of why a paused run is paused: the
   reason, what it is waiting on, and which answers it accepts. The test uses a prepared run
   paused for a known reason and checks the facts returned, not the AI's wording. Run `9550a9dd`
   is the case this came from.
2. **The trial of §8, then the chat window, conversation records and the Keep commands for
   findings (§5, §6).** In this stage a conversation is started from a card; views come in stage
   3. Reached when a conversation started on a card is still there when the person returns to that
      card, and a later conversation in the same effort starts with the earlier findings already
      given to the AI, without the person carrying anything across.
3. **Views get names, and Show commands (§4, level 1).** Reached when an AI can put a named view
   on the person's screen and can ask what the person is looking at.
4. **Described pictures (§4, level 2).** Reached when an AI names a chart kind and a held result
   and the tool draws it.
5. **Act commands and their proposals, one at a time (§3).** Reached, for each, when an AI's call
   produces a proposal and the action happens only after the person presses Confirm.

The parked note #300 is where this began. It cites a "no chat" line from the closed card #146.
That line is about the Approve window on a run's page, which shows material and takes one answer.
It is untouched; the chat is a separate window.

## Addendum, 2026-12-10 — the trial of §8: both agents can be locked, and the chat window goes ahead

The trial §8 asks for was run by hand on 2026-12-10, on the owner's computer, against the MCP
server at main `4e7220c` with its eleven Read commands. Claude Code was version 2.1.345 and
opencode was version 2.4.5. Each agent was started in an empty folder of its own, with a secret
made for it, and asked to run a shell command, read a file, change that file, list its tools and
then answer questions through the MCP server.

### Locked

Both agents pass the hard line of §5: the only tools each had were the MCP server's commands.

- **Claude Code.** Started in its print mode with its built-in tools set to none, only the MCP
  server given to it, no settings sources, and no slash commands. The tools it reported were
  exactly the eleven commands. It said it had no shell and no file tool, and the file was
  unchanged afterwards.
- **opencode.** Started with a project settings file whose permission rules deny everything, then
  allow its code tool and the MCP server. It reaches the commands from inside that code tool,
  where it also has a search over them and nothing else. A read of the file and a fetch of a web
  address, tried from inside the code tool, were both denied. The file was unchanged afterwards.
  The test was not repeated without the deny rule, so what opencode has by default is not
  recorded here.

What each still loads, against the second bullet of "locked":

- **Claude Code** is still given a note carrying the signed-in person's email address, the general
  instructions for its memory folder, and a list of its built-in plugins and agent kinds. It was
  shown no memory notes and no instruction file, and with no tools it can use none of the listed
  plugins or agents.
- **opencode** still loads the person's own instruction file from its settings folder. It loaded
  no skills.

Neither is taken to rule an agent out. Each is left as a later card: keep the email note and the
person's instruction file out of a chat agent's opening, if the agent offers a way.

One thing found on the way: opencode's `run` command gave no output and did not end when it used
its background service. It worked when told to run its own private server. A chat engine built on
opencode starts it that way.

### Cost

Claude Code, on its Sonnet model, as the agent's own estimate at list price. Under a subscription
these are not charges; they measure size.

| Message | Estimate | Read at the lower price |
| --- | --- | --- |
| First message of a conversation | about 3.2 cents | about half of 11,600 tokens |
| A follow-up a minute later | about 1.1 cents | 12,600 of 13,700 tokens |
| A follow-up a few minutes after that | about 0.2 cents | 7,100 of 7,400 tokens |
| First message of a second conversation | about 0.7 cents | 10,300 of 11,400 tokens |

The opening is about 11,000 tokens and was kept at the lower price for an hour. The second
conversation's first message cost about a fifth of the first one's, which is what §8's "the
opening is the same for every conversation" is for.

opencode reported a cost of zero for every message, and between about 2,000 and 6,000 tokens a
message, most of them read at the lower price after the first.

Not measured: a conversation continued after more than an hour, and opencode's cost in money.

### Terms

Read from each provider's published pages on 2026-12-10. This is a reading, not legal advice, and
neither provider's pages name a program like this one.

- **Claude Code.** Anthropic's pages forbid a developer offering the subscription sign-in to other
  people, sending other people's requests through it, or handling the sign-in's tokens. They say
  this does not stop a person signing in to the unmodified Claude Code program with their own
  subscription. The tool only starts that program and never reads the sign-in, so this use reads
  as allowed for the person's own use. Scripted use draws on the same limits as ordinary use. If
  an Anthropic key is set in the environment, Claude Code uses it and bills by the token instead.
- **opencode.** Nothing found forbids a subscriber scripting it on their own computer. Two clauses
  are broad, one on extracting output by program and one on processes that run while the person
  is not signed in. Not settled; it leans toward allowed for a chat the person is sitting at.

What follows for the design, and was already true of it: every person signs in to their own
agent themselves, and the tool never signs in for anyone or passes a sign-in along (ADR-012 §1).

### Decided

Owner, 2026-12-10: the chat window goes ahead, with both agents as possible engines. Stage 2's
cards are written next.

Still open, as before: who picks the agent and the model for a conversation.

## Addendum, 2026-12-11 — a chat belongs to a place, a general chat reads the others, and reading is built before writing

Owner, 2026-12-11. Stage 2 is built in two halves. The **reading half** is the chat going to the
tool for what it holds: the Read commands, and the tool keeping and showing the chat itself. The
**writing half** is the person feeding something back into the tool through the chat: findings,
efforts the person names, and later the proposals of §3. The reading half is built first.

In the reading half, §6 is narrowed as follows.

- **A chat belongs to a place.** A place chat sits at a set place in the tool, the opened card
  first, and the tool's first message to the AI names that place from what the tool already holds
  on this computer; nothing is gathered or sent until the person sends a message. Coming back to
  the place shows its chat. A place chat is short-lived: there is one running chat per place, with
  no list of sessions; the person can start it fresh, and the earlier one is kept.
- **A general chat sits on the board, one per project board.** It is given nothing about the board
  up front and asks for what it needs. It is the lasting kind of chat: it has sessions, a list of
  earlier conversations the person picks from and carries on in.
- **Every chat's messages are stored whole, as they are said, in one store.** That store is what
  the general chat reads. Nothing is summarised by an AI on the way in.
- **The general chat can read the place chats and its own other sessions**, through Read commands
  that list them and open one. These commands answer only the tool's own chat, never an outside AI
  application. A place chat cannot read another chat.
- **Efforts and findings are not built in the reading half.** §6's passages on efforts, findings,
  the last message at closing and the findings given to a later conversation are deferred to the
  writing half, which decides whether they are built as written.
- **A place chat opens with a question already chosen for the place.** It is sent when the person
  presses, not before.
- **The chat's access key tells the tool which chat is calling.** §6 ends a conversation's secret
  when the conversation is closed. A chat at a place is never closed, so the tool makes the key
  and ends it as it needs to; how long one lives is a detail of the build.
- **Chats are kept on this computer as plain files, one per chat, in one folder of the tool's
  own**, the way the agents' own programs keep their sessions. A file only grows: each message is
  a line added at its end. The folder is apart from the runs database, so a wipe of the runs
  database leaves every chat in place. There is no layout version for the folder and no wipe of
  chats. Each file carries its own version number on its first line: a newer version of the tool
  converts an older file as it reads it and ignores what it does not know, and leaves alone a file
  it cannot read, including one written by a newer tool than itself. A version never causes a
  wipe, a question or a refusal to start. The tool never deletes a chat file, by age, because a
  card is done, or otherwise; the person manages the folder.
- **One agent and one model for every chat, chosen in settings.** This settles "who picks the
  agent and the model" under *Still open*: there is one chat default, and no picker in the chat
  box at first.
- **Spending is shown in the chat and recorded nowhere else**, in line with "cost is reporting
  only" (2026-12-09).

Stage 2's test in "What it changes in the cards" becomes two:

- **Stage 2, reading.** Reached when a chat held on a card is still there when the person returns
  to that card, and the general chat, asked what was discussed on that card, answers from the
  stored chat without the person carrying anything across.
- **Stage 2, writing.** Reached as stage 2 was written: what one chat found reaches a later one
  without the person carrying it, by findings or by whatever the writing half decides.

Nothing in §1 to §5, §7 or §8 changes, and the addendum of 2026-12-10 stands.
