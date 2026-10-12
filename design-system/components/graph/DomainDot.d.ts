import type { ReactNode } from 'react'

/** A node's topic identity, rendered as a round dot. */
export interface DomainDotProps {
  /** a RING hue name (`'teal'`, `'iris'` — what a general corpus passes) or one of the
   *  shipped example palette's codes (`'net'`, `'sec'`). A ring name always wins, so a
   *  corpus need never adopt the example's vocabulary. Unknown or absent draws the anchor
   *  swatch — a dot, not a gap. */
  topic?: string
  /** @deprecated the same prop under its old, narrower name — the palette is no longer a
   *  fixed set of six CS domains. Pass `topic`. Still honoured; `topic` takes precedence. */
  domain?: string
  /** px; 9 in rows and chips, 12+ in headers */
  size?: number
  /** paper halo, for dots sitting on a coloured or busy ground */
  ring?: boolean
  /** THE CORPUS ROOT: a hollow ring (hairline `--text-3`, no fill) instead of a filled dot.
   *  Wins over `topic`/`domain`.
   *  A corpus has one node above its top-level topics — `Computer Science` over the six
   *  territories in the shipped example — and by the owner's ruling (2026-09-15) it is a node
   *  like any other: drawn in the tree, in an ancestry, as a map level. It simply has no topic,
   *  because it contains every topic.
   *  DO NOT REACH FOR THE UNKNOWN-TOPIC FALLBACK INSTEAD. Passing no topic at all also gives a
   *  neutral mark, and it is the wrong sentence: `domainToken()`'s grey anchor means "a topic
   *  nobody has a hue for", and a filled grey dot among filled hue dots reads as a territory
   *  whose colour failed to load. Hollow reads as "holds the others, has no topic of its own". */
  root?: boolean
}
/**
 * THE RING, IN HUE ORDER — sixteen names matching `--hue-<name>` in `tokens/colors.css`.
 *
 * This is the READING order, not the assignment order. **`TOPIC_WALK` is the load-bearing
 * array**: a bit-reversal permutation, so the first four topics of a corpus land 80° or more
 * apart. Assigning by hue order would give a three-topic corpus rose, brick and clay — three
 * warm reds, which is the fault this palette exists to fix.
 *
 * **Sixteen is the ceiling, and it is honest rather than technical.** Colour is carried by a 7px
 * dot and a 1.5px border; past about twelve hues a reader cannot name a mark without the legend.
 * A corpus with more than sixteen top-level topics wants the arc grading — a family owns a hue,
 * its children take steps inside its 46° arc (`src/model/color.ts`, unchanged) — not a
 * seventeenth slot.
 *
 * The angles are tuned rather than stepped: even 22.5° steps clump through the blue-greens,
 * where OKLCH hue is least perceptually uniform, and leave a 50° hole between magenta and red.
 */
export const HUE_RING: string[]
/** Indices into `HUE_RING`, in the order a host hands hues out. Reordering it re-colours every
 *  corpus that never overrode a slot by hand — data, not a list to tidy. */
export const TOPIC_WALK: number[]
/** Topics walk `TOPIC_WALK` forward; relation kinds walk it BACKWARD. Always true; exported so
 *  the rule is discoverable from the module rather than only from prose.
 *
 *  The consequence is the useful part: **the first eight topics and the first eight relation
 *  kinds of a corpus are hue-disjoint by construction.** The families meet in the middle only
 *  once both are eight deep, and past that they share hues — relation kinds are told apart by hue
 *  ALONE (the owner's call, 2026-08-21j), so hues cannot be held back from them permanently.
 *  Where they do share, ROLE is the whole of what separates them: a filled mark against a line.
 *
 *  A first version had relations start four places along the same DIRECTION, which reproduced the
 *  topic sequence exactly — relation 1 drew the same clay as topic 5, on a card whose caption said
 *  collisions took a deep corpus. */
export const RELATION_WALK_REVERSED: boolean
/**
 * A ring hue in one of its five roles: `''` MARK (a dot, a 1.5px border), `'ink'` (a label in the
 * hue, AA on white), `'stroke'` (a hairline — LIGHTER than the mark, because a connector is never
 * drawn above the weight of what it connects), `'wash'` (a fill on `--surface-paper`),
 * `'wash-raised'` (the same on a white face, and a step STRONGER, since a wash cannot tint white).
 *
 * WHAT A CALLER MUST NOT DO: assemble the custom property name by hand. `var()` on an undefined
 * property resolves to transparent, so a mistyped role or hue draws NOTHING rather than failing —
 * the same silent fault `edgeHue()` exists to prevent on the relation side.
 *
 * Lower case, so it does not reach `window.<Namespace>`; a consuming page uses `HUE_RING` and the
 * token name, or the component.
 */
export function hueToken(name: string, role?: '' | 'ink' | 'stroke' | 'wash' | 'wash-raised'): string
/** the nth topic's hue name, off `TOPIC_WALK`. Wraps at 16 */
export function topicHue(n: number): string
/** the nth relation kind's hue name — the same walk, read from the far end */
export function relationHue(n: number): string
/**
 * THE SHIPPED EXAMPLE PALETTE, ONE COPY — `{ sys, math, cs, net, sec, se }`, now pointing at ring
 * slots rather than at six hexes of its own.
 *
 * It is an EXAMPLE of one corpus's assignment, kept because the current corpus still renders it —
 * **not the product's vocabulary.** Nothing new should reference a `--domain-*` name; take a ring
 * slot. The six hues shifted slightly on 2026-08-21j when they became slots, so a view that draws
 * one of these beside its `--domain-*-raw` twin is wrong in a new way as well as the old one.
 *
 * This exact map was declared privately in SIX component files until 2026-08-21h (here,
 * `NodeChip`, `TreeRow`, `TrailChip`, `AppHeader`, `DocHeader`): six places to add a topic, five
 * chances to miss one, and nothing that would report a miss — the hue would simply fall through to
 * the anchor swatch on some surfaces and not others.
 *
 * **The app got here first.** `src/ds/graph/vocab.ts` carries `DOMAIN_TOKEN` and every port
 * imports it; `DocHeader.tsx`'s docblock records the deviation in as many words. The name matches
 * theirs so a port is an import rather than a rename.
 */
export const DOMAIN_TOKEN: Record<string, string>
/** Every value a topic needs, so no call site chooses a role: `{ hue, mark, ink, stroke, wash,
 *  washRaised, ghost }`. `hue` is the resolved ring name, or `null` for an unknown topic — whose values
 *  are all anchor fallbacks, so it draws as a grey mark rather than as nothing.
 *
 *  **WHY THIS EXISTS RATHER THAN A DOCUMENTED RULE.** *A topic is a filled mark; a relation is a
 *  line in the stroke role* is what keeps the two data families apart where their hues meet, and
 *  until 2026-08-21j it was prose: `hueToken('teal', 'stroke')` on a dot compiles perfectly and
 *  nothing reports it. Data colour is the worst place in a system to leave a rule in prose,
 *  because a MACHINE applies it — per row, at runtime, thousands of times, with nobody looking. A
 *  chrome token can be left to a person's judgement; a categorical scale cannot.
 *
 *  `stroke` is included even though a topic does not normally draw one: a topic's own hairline (a
 *  rail's rung, a tree's guide) is the one case, and omitting it would send a caller back to
 *  assembling a token name by hand.
 *
 *  `ghost` IS THE ROLE FOR A GROUP'S NAME WRITTEN ACROSS ITS CHILDREN — the map's region heading
 *  behind the cells belonging to it — AND IT IS AN OPAQUE COLOUR. **Paint it above every fill and
 *  every selection wash; never composite it through them, and never draw it as the hue at an
 *  alpha.** That is a caller obligation, not an implementation note: an alpha'd ghost composites
 *  differently over each child and changes value mid-word, which is a background layer reporting
 *  what is under it. Owner, on the shipped map, 2026-09-18: "i dont like how the background text
 *  has different shades across different nodes … it attracts attention to something that should
 *  be in the background."
 *
 *  Its L 0.800 / C 0.070 are CHOSEN — the owner's pick at 1:1 on 2026-09-30
 *  (`guidelines/map-ghost-zoomed.html`) over the 0.640 / 0.110 that shipped, which was as dark as a
 *  label and fought the child names across it. They sit INSIDE the family fills
 *  (`nestedFamilyPaint`, L 0.720–0.900): a little lighter than a dark child, a little darker than a
 *  light one. **The ghost heading wears NO case of its own** — no white outline, no paper stroke;
 *  a white outline on it is what drew the halo behind the child names. **A cell name crossing it
 *  must survive on `LabelCut.case`, never on this being light** — that pairing is the whole reason
 *  the ghost is allowed to be opaque. */
export function topicPaint(topic?: string): { hue: string | null; mark: string; ink: string; stroke: string; wash: string; washRaised: string; ghost: string }
/**
 * THE NEXT FREE TOPIC HUE — the assignment as a call rather than as a sentence. Pass the hue names
 * a corpus has already used, in any order; get back `{ n, hue }`.
 *
 * **This was the last rule left in prose, and the most important one.** `topicHue(n)` needs an
 * `n` and nothing computed it, so a host was free to assign by corpus index or by hashing a name —
 * either of which discards the whole point of `TOPIC_WALK` (a three-topic corpus gets three warm
 * reds), silently, with nothing to report it.
 *
 * **WHAT A HOST STILL OWNS, legitimately: STORAGE.** The slot is written onto the topic when it is
 * created, never recomputed from position — recompute it and every colour shifts the moment
 * someone deletes a sibling or reorders the tree. This function chooses; the host remembers. That
 * is the real boundary, and it is the one line of this rule a design system cannot cross.
 *
 * Past sixteen it WRAPS rather than failing, and the wrap is a real answer rather than a
 * concession: a corpus that deep should be grading inside a family's arc, and returning nothing
 * would only push a caller into inventing a seventeenth colour of its own.
 */
export function nextTopicSlot(taken?: string[]): { n: number; hue: string }
/** The same for relation kinds — the walk read backward, so a corpus's first eight kinds never
 *  collide with its first eight topics. */
export function nextRelationSlot(taken?: string[]): { n: number; hue: string }
/** A GitHub label as a host may hold it: GitHub's own `{ name, color }` (`color` the six-digit hex
 *  GitHub returns, with or without '#'), or a bare name. Pass GitHub's object whenever you have it. */
export type IssueLabel = string | { name: string; color?: string | null }
/** the label's name, from either shape */
export function LabelName(label: IssueLabel): string
/** 0.03 — below this OKLab chroma a GitHub colour is a grey, and the label stays the neutral chip. CHOSEN */
export const LABEL_GREY_CHROMA: number
/**
 * THE PAINT FOR A LABEL CHIP (owner 2026-10-12). Labels differ per repository, so the colour is
 * worked out at runtime, never chosen ahead of time:
 * 1. a GitHub `color` is SNAPPED to the nearest of the sixteen ring hues by hue angle, so the repo
 *    owner's meaning (red `bug`) survives inside this palette;
 * 2. a grey GitHub colour (chroma under `LABEL_GREY_CHROMA`) gives the neutral chip, `hue: null`;
 * 3. no colour at all: a hash of the lower-cased name picks a ring hue, the same on every board and
 *    visit. Nothing is stored and nothing needs storing.
 * Two close GitHub colours, or two hashed names, can share a hue; that is accepted. Draw the chip
 * with `LabelChip`, never by reading this into your own styles.
 */
export function LabelPaint(label: IssueLabel): { hue: string | null; wash: string; ink: string }
/**
 * THE NUMBER OF SLOTS A FAMILY GRADES INTO. **Five is DERIVED, not chosen** — a map is a planar
 * graph, so by the four-colour theorem four colours always suffice to give every pair of TOUCHING
 * regions different ones, and the fifth is head-room for a greedy assignment. Do not add a sixth
 * to get more variety: the slots are spread across one usable range, so a sixth does not add a
 * colour, it shrinks all five gaps. That is exactly what the six-slot ladder this replaces did —
 * measured on the owner's real level-4 cells, five spread slots beat six crowded ones by 29% on
 * the worst shared border (0.0520 against 0.0404, OKLab ΔE).
 */
export const FAMILY_SLOTS: number
/**
 * THE SLOT ASSIGNMENT — the rule that decides which of two touching regions goes lighter, handed
 * back as a call because a machine applies it per region at runtime with nobody looking.
 *
 * `neighbours[i]` is the list of region indices region `i` SHARES A BORDER WITH; `family[i]` is
 * that region's lineage family. Returns one slot per region, for `nestedFamilyPaint`.
 *
 * **A graph colouring guarantees two touching regions get DIFFERENT slots. It says nothing about
 * how far apart the two colours are.** That is the failure this exists to prevent, and no
 * reviewer would catch it at a call site: take the lowest free slot, as every textbook greedy
 * does, and the assignment crowds the low indices — measured worst border 0.0269 against 0.0569
 * for the same colours differently distributed. This picks the free slot FURTHEST from what its
 * neighbours already hold, in DSATUR order.
 *
 * EDGES BETWEEN DIFFERENT FAMILIES ARE IGNORED: two touching regions in different families are
 * already separated by hue, so constraining them would spend a slot saying what hue said. Pass
 * `family` as one repeated value to constrain every edge instead.
 *
 * WHAT A HOST OWNS: the topology — only the host knows which regions touch, and it knows it from
 * its own tessellation, NEVER from the tree (two cousins can share a border; two siblings can be
 * nowhere near each other). And storage, if the assignment must survive an edit.
 */
export function familySlots(neighbours?: number[][], opts?: { family?: string[] }): number[]
/**
 * WHICH SHADE OF ITS OWN HUE A TOP-LEVEL TOPIC TAKES, once the palette has wrapped and two
 * same-hue territories turn out to TOUCH. Same adjacency `familySlots()` takes, plus the STORED
 * ring-hue name per region; returns one slot per region for `nestedFamilyPaint`.
 *
 * **The wrap is deliberate and this is not a seventeenth colour.** `nextTopicSlot()` walks sixteen
 * hues and then wraps, so a corpus's 17th topic gets the 1st topic's hue exactly. On a dot or a
 * chip that costs nothing. On a MAP it can cost everything: two identical fills sharing a border
 * read as one region, so a 60-node graph silently draws as a 40-node one, and by the owner's
 * ruling (2026-09-05) nothing may report it — no prompting to group topics, no threshold, no
 * notice. A picture this system must draw correctly and silently is a call, not a documented rule.
 *
 * **The guarantee to check a port against: the fault depends on ADJACENCY, not on the count.** A
 * region with no same-hue neighbour keeps slot 0, so for any map whose twins do not touch — every
 * map of sixteen topics or fewer included — this returns all zeros and not one territory changes
 * colour. The disambiguation is invisible until it is needed.
 *
 * **DERIVE THIS, DO NOT STORE IT, and that is not the same answer as the hue's.** A topic's hue is
 * stored the moment it is assigned (owner, 2026-09-05) so reopening a map never re-colours it:
 * that is identity. A slot here is a fact about who a region touches; it changes when a node is
 * added or the layout re-solves, and a saved copy is an answer to a question whose inputs moved.
 * Two decisions per territory, on the two clocks they rot on: stored hue, derived shade.
 *
 * `hue[i]` is region `i`'s stored hue name; `neighbours[i]` the regions it shares a border with —
 * the host's GEOMETRY, never its tree (see `familySlots`). Only same-hue neighbours are compared:
 * a rose beside a jade is already two families apart.
 *
 * **The NEAREST slot that clears `TOPIC_SEPARATION_MIN`, not the furthest — a deliberate departure
 * from `familySlots()`.** That rule maximises the smallest gap, which is right inside a family
 * where many regions spread across all five slots. At generation 0 every region that is not a
 * touching twin is pinned at slot 0, so exactly one region moves and "furthest" is always slot 4:
 * the graded twin came out as the single saturated cell on an otherwise pastel map, which makes
 * the disambiguated territory read as the most important one. Enough separation to see the border,
 * not enough to shout.
 *
 * **The ladder is shared with the nested tiers, so a fill value alone never identifies a tier.** A
 * generation-0 twin at slot 1 draws what a nested descendant at slot 1 draws. Depth is carried by
 * the ancestor boundary ladder, never by fill — the same reason `nestedFamilyPaint` dropped depth.
 */
export function topicSlots(neighbours?: number[][], opts?: { hue?: string[] }): number[]
/**
 * The separation in OKLab a touching same-hue pair must clear. **CHOSEN, not derived — do not
 * re-derive it.** Calibrated against a number already shipping: inside a family the closest
 * touching pair on the real corpus measures 0.0466 and reads correctly, so 0.045 sits just under
 * it and the ladder's first rung (0.0496) clears. The province-tier pass treated under 0.020 as
 * two regions reading as one, which is the other end of the scale.
 */
export const TOPIC_SEPARATION_MIN: number
/**
 * The capitalised way into this file's lower-case resolvers, for specimen cards and for any raw
 * consuming page: only capitalised exports reach `window.<Namespace>`, so `topicSlots`,
 * `nestedFamilyPaint` and `topicPaint` are otherwise unreachable from a plain HTML file's script.
 * The SAME function objects — `TopicMath.slots` IS `topicSlots`, not a second implementation.
 *
 * It exists so a card can render the REAL resolved colour instead of duplicating the ladder
 * locally, which is the one thing this project's audit exists to catch on a card.
 */
export const TopicMath: {
  slots: typeof topicSlots
  paint: typeof nestedFamilyPaint
  flat: typeof topicPaint
  hue: typeof topicHue
  next: typeof nextTopicSlot
  /** the OKLab distance between two slots on the ladder — the number a specimen quotes rather
   *  than a claim about how different two fills look */
  sep: (a: number, b: number) => number
  /** `TOPIC_SEPARATION_MIN`, reachable from a card without a second import */
  floor: number
}
/**
 * PAINT FOR A NODE NESTED ARBITRARILY DEEP INSIDE ONE FAMILY'S HUE — a map territory four levels
 * into a domain, a tree branch several folds deep, anywhere a whole subtree shares one
 * `topicPaint()` hue and would read as a single undifferentiated blob.
 *
 * Pass the `slot` that `familySlots()` gave this node. That is the whole input: WHICH OF MY
 * NEIGHBOURS AM I NOT.
 *
 * **Hue is pinned to ±6° of the family; lightness and chroma carry the separation.** That split
 * is a claim about reading, not about arithmetic: a person reads a hue difference as A DIFFERENT
 * FAMILY and a lightness/chroma difference as the same colour, a bit different. The ladder this
 * replaces allowed ±42°, and on the shipped palette that is fatal — amber sits at 65°, its
 * nearest ring neighbours only 23° either side, so 65 + 42 = 107° lands squarely on `olive`. The
 * owner's level-4 screenshots showed olive cells inside an amber domain; they were not
 * misassigned, they were amber plus the largest step the ladder permitted.
 *
 * **DEPTH IS NOT A CHANNEL, and this reverses OB-086 deliberately.** Measured against the app's
 * real corpus, depth is the wrong axis: what makes two regions confusable is not how deep they
 * are, it is WHO THEY TOUCH, and two siblings at one depth very often share a border
 * (`receipts/b656ebc.md`). The depth term also spent range the neighbour axis needed, and on a
 * map it is redundant twice over — a child sits INSIDE its parent's outline, and the host already
 * draws an ancestor boundary ladder. **A caller that wants depth legible spends a boundary weight
 * on it, never a lightness step.**
 *
 * Returns raw `oklch()` strings, not `var()` — a shifted hue has no named token to point at.
 *
 * `index`/`of` still work, mapped to `slot` by position, and are deprecated because their MEANING
 * changed rather than their name: a position among siblings is not an adjacency-safe slot, and two
 * siblings that share a border can perfectly well be handed the same one. `depth` is accepted and
 * ignored. Migrate to `slot`.
 */
export function nestedFamilyPaint(domain?: string, opts?: { slot?: number; /** @deprecated positional, not adjacency-safe — pass `slot` from `familySlots()` */ index?: number; /** @deprecated no longer read */ of?: number; /** @deprecated no longer read — put depth on the boundary weight */ depth?: number }): { hue: string | null; fill: string; stroke: string }
/**
 * A rendered swatch demonstrating a resolved paint, for specimen cards. `topicPaint()` and
 * `nestedFamilyPaint()` are deliberately lowercase and do not reach `window.<Namespace>` — a
 * raw card HTML file can only see capitalised exports off the bundle. This component exists so
 * a card can render the REAL resolved colour instead of duplicating the maths locally, which
 * this project's own audit exists to catch. Not a production mark — hosted by specimen cards
 * only (`nested-family.card.html`).
 */
export interface FamilySwatchProps {
  domain?: string
  label?: ReactNode
  /** 'flat' (default) = topicPaint(domain).washRaised; 'nested' = nestedFamilyPaint(domain, { slot }) */
  variant?: 'flat' | 'nested'
  /** which of the FAMILY_SLOTS steps to draw */
  slot?: number
  fontSize?: number
}
export function FamilySwatch(props: FamilySwatchProps): JSX.Element
/**
 * A topic resolved to a colour, with the fallback applied — so an unknown topic draws as a DOT
 * rather than as a gap. Prefer this to indexing a map: the fallback is part of the rule, not a
 * guard each caller re-invents.
 *
 * Resolution order: a RING NAME first, then the example palette's codes, then the anchor swatch.
 *
 * ONE READER DIFFERS ON PURPOSE: `DocHeader`'s title maps the fallback back to `--text-1`, because
 * a name with no known topic is still a name. Lower case, so it does not reach
 * `window.<Namespace>`; a consuming page uses `DomainDot`, or `HUE_RING` / `DOMAIN_TOKEN` if it
 * must have the raw maps.
 */
export function domainToken(domain?: string): string
export function DomainDot(props: DomainDotProps): JSX.Element
