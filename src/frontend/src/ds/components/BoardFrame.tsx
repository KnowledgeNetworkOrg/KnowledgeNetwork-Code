/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics, selectors and helpers beside the components, as its module does. */
import { Fragment, useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent, ReactNode, RefObject } from 'react'
import { Spinner } from './Spinner'
import { DIGIT_DROP, SortMark } from './NeedsYou'
import { Check } from './VersionedGroup'
import { CloseMark } from './CloseMark'
import { IconButton, useClipped } from './IconButton'
import { PillButton } from './PillButton'
import { TextInput } from './TextInput'
import { PaneDivider } from './PaneDivider'

/** The board's numbers. `column` 270 is derived: a 250px card, the width `TITLE_LINE_MAX` was judged at, plus the well's 10px padding each side. Every well keeps the drawn bar's 12px strip on its right whether it scrolls or not, so cards are one width across the board in every engine: 270 less 16 each side, 238. `gap` 12, `pad` 18, `radius` 16, `well` 10, `titleTop` 16 and `titleBottom` 12 are chosen. `bottom` 0 is chosen: a long column's cards are cut at the window's edge, which says it scrolls; the frame's sideways bar floats over their foot. `head` 40 is chosen: the column title's height, floating over the well's top. */
export const BOARD_METRICS = { column: 270, gap: 12, pad: 18, radius: 16, well: 10, titleTop: 16, titleBottom: 12, bottom: 0, head: 40 }

/** @deprecated no longer drawn: the column title is frosted glass over the cards and needs no shadow. Kept so an import does not break; draw nothing with it. */
export const BOARD_STUCK_SHADOW = '0 8px 10px -8px rgba(53, 49, 42, 0.22)'

/** The column title's frosted glass: the column's own colour at 74%, blurred, so a card scrolling up is seen passing UNDER the title instead of being sliced on a line. Over the empty column it is the column's colour exactly. */
export const COLUMN_GLASS = { fill: 'color-mix(in srgb, var(--surface-sunken) 74%, transparent)', blur: 'blur(10px) saturate(1.1)' }

/** One project board the menu offers: `key` the project's node id, `name` its GitHub title, `detail` a quieter second line (the repository it reads), `open` how many of its items are open, `group` the owner it is listed under, `layout` its first view's layout lower-cased (`board`, `table`, `roadmap`), and `mark` to replace the icon. */
export interface BoardProject { key: string; name: string; detail?: string; open?: number; group?: string; layout?: string; mark?: ReactNode }

/** One of this computer's projects, in the order the computer lists them: `path` its checkout, drawn whole on its own line; `key` the board row it switches to (null when the menu has no such board); `name`; `detail` its quieter line, the board's address; `open` how many of the board's items are open; `problem` why it has no board, drawn in place of the address. */
export interface ListedProject { path: string; key: string | null; name: string; detail?: string; open?: number; layout?: string; problem?: string }

/** What makes the menu manage this computer's projects. Each edit names a project by its checkout and resolves to the refusal in words, or null once saved and read back. `removeRefusal` says why a project cannot be removed now, or null. */
export interface ProjectMenuManage {
  listed: ListedProject[]
  onMove: (path: string, to: number) => Promise<string | null>
  onRemove: (path: string) => Promise<string | null>
  onAdd: (path: string) => Promise<string | null>
  removeRefusal?: (path: string) => string | null
}

/** The list with the item at `from` taken out and put back at `to`; an index outside the list leaves it as it was. */
export function MoveListed<T>(list: T[], from: number, to: number): T[] {
  if (from < 0 || from >= list.length || to < 0 || to >= list.length || from === to) return list
  const next = list.slice()
  const [one] = next.splice(from, 1)
  next.splice(to, 0, one)
  return next
}

/** The side menu's numbers: 320 wide to start and on reset, 260 to 560 while dragged (never past 86% of the shell), rows 52, tiles 32, its head 52, the brand box 34, and the scrim half a dialog's. */
export const PROJECT_MENU = { width: 320, minWidth: 260, maxWidth: 560, row: 52, tile: 32, head: 52, trigger: 34, scrim: 0.5, side: 'left' as const, enter: '--dur-enter', enterEase: '--ease-settle', leave: '--dur-move', leaveEase: '--ease-soft' }
export const PROJECT_STORE_KEY = 'kn-code.project'
export const PROJECT_WIDTH_KEY = 'kn-code.project-menu-width'
export const ProjectStore = {
  read(): string | null { try { return localStorage.getItem(PROJECT_STORE_KEY) } catch { return null } },
  write(key: string | null) { try { if (key == null) localStorage.removeItem(PROJECT_STORE_KEY); else localStorage.setItem(PROJECT_STORE_KEY, String(key)) } catch { /* forgets */ } },
  readWidth(): number | null { try { const n = parseFloat(localStorage.getItem(PROJECT_WIDTH_KEY) ?? ''); return Number.isFinite(n) ? n : null } catch { return null } },
  writeWidth(px: number | null) { try { if (px == null) localStorage.removeItem(PROJECT_WIDTH_KEY); else localStorage.setItem(PROJECT_WIDTH_KEY, String(Math.round(px))) } catch { /* forgets */ } },
}

/** GitHub marks a project by its layout, and so do we: Octicons project-16, table-16 and project-roadmap-16 (MIT), filled in `currentColor`. Unknown layouts draw the board. */
const OCTICON: Record<string, string[]> = {
  board: ['M1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25V1.75C0 .784.784 0 1.75 0ZM1.5 1.75v12.5c0 .138.112.25.25.25h12.5a.25.25 0 0 0 .25-.25V1.75a.25.25 0 0 0-.25-.25H1.75a.25.25 0 0 0-.25.25ZM11.75 3a.75.75 0 0 1 .75.75v7.5a.75.75 0 0 1-1.5 0v-7.5a.75.75 0 0 1 .75-.75Zm-8.25.75a.75.75 0 0 1 1.5 0v5.5a.75.75 0 0 1-1.5 0ZM8 3a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 8 3Z'],
  table: ['M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25ZM6.5 6.5v8h7.75a.25.25 0 0 0 .25-.25V6.5Zm8-1.5V1.75a.25.25 0 0 0-.25-.25H6.5V5Zm-13 1.5v7.75c0 .138.112.25.25.25H5v-8ZM5 5V1.5H1.75a.25.25 0 0 0-.25.25V5Z'],
  roadmap: ['M4.75 7a.75.75 0 0 0 0 1.5h4.5a.75.75 0 0 0 0-1.5h-4.5ZM5 4.75A.75.75 0 0 1 5.75 4h5.5a.75.75 0 0 1 0 1.5h-5.5A.75.75 0 0 1 5 4.75ZM6.75 10a.75.75 0 0 0 0 1.5h4.5a.75.75 0 0 0 0-1.5h-4.5Z', 'M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25Zm1.75-.25a.25.25 0 0 0-.25.25v12.5c0 .138.112.25.25.25h12.5a.25.25 0 0 0 .25-.25V1.75a.25.25 0 0 0-.25-.25Z'],
}
export function ProjectIcon({ layout = 'board', size = 16 }: { layout?: string; size?: number }) {
  const d = OCTICON[layout] || OCTICON.board
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 16 16" fill="currentColor" data-octicon={layout} style={{ display: 'block', flexShrink: 0 }}>{d.map((x, i) => <path key={i} d={x} />)}</svg>
}

export interface ProjectMenuResize {
  onDrag?: (d: number) => void
  onDragEnd?: (d: number) => void
  onReset?: () => void
  now?: number
  min?: number
  max?: number
}

export interface ProjectMenuPanelProps {
  projects?: BoardProject[]
  project?: string
  onPick?: (key: string) => void
  onClose?: () => void
  slide?: number
  label?: string
  transition?: string
  panelRef?: RefObject<HTMLDivElement | null>
  onKeyDown?: (e: ReactKeyboardEvent<HTMLDivElement>) => void
  width?: number
  resize?: ProjectMenuResize
  manage?: ProjectMenuManage
}

/** The side menu's panel alone, the thing `ProjectMenu` slides: `slide` runs 0 (off the left edge) to 1 (fully in), and it fills its box's height. For specimens only; the app mounts `ProjectMenu`. */
export function ProjectMenuPanel({ projects = [], project, onPick, onClose, slide = 1, label = 'Projects', transition, panelRef, onKeyDown, width, resize, manage }: ProjectMenuPanelProps) {
  const M = PROJECT_MENU
  const listedKeys = new Set(manage ? manage.listed.flatMap((l) => (l.key ? [l.key] : [])) : [])
  const others = projects.filter((p) => !listedKeys.has(p.key))
  const groups: { name: string; items: BoardProject[] }[] = []
  for (const p of others) { const g = p.group || ''; const at = groups.find((x) => x.name === g); if (at) at.items.push(p); else groups.push({ name: g, items: [p] }) }
  return (
    <div ref={panelRef} role="menu" aria-label={label} data-project-menu="" tabIndex={-1} onKeyDown={onKeyDown}
      style={{ outline: 'none', position: 'absolute', left: 0, top: 0, bottom: 0, display: 'flex', flexDirection: 'column', boxSizing: 'border-box', width: width || M.width, maxWidth: '86%', background: 'var(--surface-raised)', borderRight: '1px solid var(--border-strong)', boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', transform: 'translateX(' + ((slide - 1) * 100) + '%)', transition: transition || 'none', willChange: 'transform' }}>
      <div style={{ flex: 'none', display: 'flex', alignItems: 'center', gap: 8, height: M.head, boxSizing: 'border-box', padding: '0 10px 0 20px', borderBottom: '1px solid var(--border-rule)' }}>
        <span style={{ fontSize: 15, fontWeight: 600, color: 'var(--text-1)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', minWidth: 0 }}>{label}</span>
        <span style={{ fontSize: 13, fontWeight: 500, color: 'var(--text-3)', fontVariantNumeric: 'tabular-nums' }}>{projects.length}</span>
        {onClose ? <PanelClose onClose={onClose} /> : <span style={{ marginLeft: 'auto' }}></span>}
      </div>
      <div style={{ flex: 1, minHeight: 0, overflowY: 'auto', padding: '8px 10px 14px', display: 'flex', flexDirection: 'column', gap: 2 }}>
        {!projects.length && !manage ? <p style={{ margin: 0, padding: '14px 10px', fontSize: 13, color: 'var(--text-3)' }}>No projects to show yet.</p> : null}
        {manage ? <ListedGroup manage={manage} project={project} onPick={onPick} /> : null}
        {manage && groups.length ? <div role="presentation" style={GROUP_HEAD}>Other boards</div> : null}
        {groups.map((g) => (
          <Fragment key={g.name || '-'}>
            {g.name ? <div role="presentation" style={{ padding: '12px 10px 6px', fontSize: 12, fontWeight: 600, color: 'var(--text-3)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{g.name}</div> : null}
            {g.items.map((p) => <ProjectRow key={p.key} p={p} on={p.key === project} onPick={() => onPick && onPick(p.key)} />)}
          </Fragment>
        ))}
      </div>
      {resize ? <PaneDivider label="resize the project menu" {...resize} style={{ position: 'absolute', top: 0, bottom: 0, right: -PANE_HALF, zIndex: 1 }} /> : null}
    </div>
  )
}
const PANE_HALF = 7
const GROUP_HEAD: CSSProperties = { padding: '12px 10px 6px', fontSize: 12, fontWeight: 700, color: 'var(--text-2)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }

/** Six dots: the grip a listed project is dragged by. */
/** The text with a place to break after every slash, so a path or an address wraps at its folders before it breaks inside a name. */
function SlashBreaks({ text }: { text: string }) {
  return <>{text.split(/(?<=[\\/])/).map((part, i) => <Fragment key={i}>{i ? <wbr /> : null}{part}</Fragment>)}</>
}
function CopyMark() {
  return (
    <svg aria-hidden="true" width="13" height="13" viewBox="0 0 13 13" fill="none" stroke="currentColor" strokeWidth="1.25" style={{ display: 'block' }}>
      <rect x="4.5" y="4.5" width="7" height="7" rx="1.5" />
      <path d="M8.5 2.5v-.5a1 1 0 0 0-1-1h-5a1 1 0 0 0-1 1v5a1 1 0 0 0 1 1h.5" strokeLinecap="round" />
    </svg>
  )
}
function GripMark() {
  return (
    <svg aria-hidden="true" width="8" height="14" viewBox="0 0 8 14" fill="currentColor" style={{ display: 'block' }}>
      {[0, 1, 2].map((row) => [0, 1].map((col) => <circle key={row + '-' + col} cx={1.5 + col * 5} cy={2 + row * 5} r={1.4} />))}
    </svg>
  )
}

/**
 * This computer's projects, in its order: each moved by its grip or with Alt+↑/↓, removed after a question (✕, or Delete on its row), and a field to add one by its checkout folder.
 * A move is drawn at once and undone if the save is refused; an add or a removal waits for the save.
 */
function ListedGroup({ manage, project, onPick }: { manage: ProjectMenuManage; project?: string; onPick?: (key: string) => void }) {
  const [pending, setPending] = useState<string[] | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // What the last copy did, said quietly; any other act clears it.
  const [note, setNote] = useState<string | null>(null)
  const [confirming, setConfirming] = useState<string | null>(null)
  const [adding, setAdding] = useState(false)
  const [folder, setFolder] = useState('')
  const [drop, setDrop] = useState<{ from: number; at: number } | null>(null)
  const group = useRef<HTMLDivElement>(null)
  // Where the keyboard goes once the rows settle: a row by its path, the add row, or the question's Keep.
  // A row that moves, or a control that is swapped for another, would otherwise leave focus on the page itself.
  const refocus = useRef<string | null>(null)
  const paths = manage.listed.map((l) => l.path)
  const shown = pending ? pending.flatMap((p) => manage.listed.filter((l) => l.path === p)) : manage.listed
  useLayoutEffect(() => {
    const want = refocus.current, root = group.current
    if (!want || !root) return
    const active = document.activeElement
    // Moved on by the person meanwhile: leave the keyboard where they put it.
    if (active && active !== document.body && !root.contains(active)) { refocus.current = null; return }
    const target = want === TO_ADD ? root.querySelector<HTMLElement>('[data-listed-add]')
      : want === TO_KEEP ? Array.from(root.querySelectorAll<HTMLElement>('[role="alertdialog"] button')).pop() || null
      : Array.from(root.querySelectorAll<HTMLElement>('[data-listed-path]')).find((el) => el.dataset.listedPath === want) || null
    if (!target || (target as HTMLButtonElement).disabled) return
    if (active !== target) target.focus({ preventScroll: true })
    if (!busy) refocus.current = null
  })
  const run = async (edit: () => Promise<string | null>, drawn: string[] | null) => {
    setBusy(true); setError(null); setNote(null)
    if (drawn) setPending(drawn)
    const refusal = await edit()
    setBusy(false); setPending(null)
    if (refusal) setError(refusal)
    return refusal
  }
  const move = (from: number, to: number) => {
    if (busy) return
    const drawn = MoveListed(paths, from, to)
    if (drawn === paths) return
    refocus.current = paths[from]
    void run(() => manage.onMove(paths[from], to), drawn)
  }
  const askRemove = (l: ListedProject) => {
    if (busy) return
    const refusal = manage.removeRefusal ? manage.removeRefusal(l.path) : null
    setError(refusal); setNote(null)
    setConfirming(refusal ? null : l.path)
    refocus.current = refusal ? l.path : TO_KEEP
  }
  const keep = (path: string) => { setConfirming(null); refocus.current = path }
  const remove = async (path: string) => {
    // A run may have started since the question was asked.
    const late = manage.removeRefusal ? manage.removeRefusal(path) : null
    if (late) { setError(late); setConfirming(null); refocus.current = path; return }
    const at = paths.indexOf(path)
    const next = paths[at + 1] || paths[at - 1] || TO_ADD
    const refusal = await run(() => manage.onRemove(path), null)
    if (refusal) { refocus.current = TO_KEEP; return }
    setConfirming(null)
    refocus.current = next
  }
  // Text inside a row cannot be selected, so the path is copied for the person.
  const copy = async (l: ListedProject) => {
    setError(null); setNote(null)
    try {
      await navigator.clipboard.writeText(l.path)
      setNote('Copied the folder path of ' + l.name + '.')
    } catch {
      setError('The folder path could not be copied. It is also on the Settings page, under This computer.')
    }
  }
  const closeAdd = () => { setAdding(false); setFolder(''); setError(null); refocus.current = TO_ADD }
  const add = async () => {
    const wanted = folder.trim()
    if (!wanted || busy) return
    const refusal = await run(() => manage.onAdd(wanted), null)
    if (!refusal) { setAdding(false); setFolder(''); refocus.current = TO_ADD }
  }
  const atOf = (e: { clientY: number; currentTarget: HTMLElement }, i: number) => {
    const r = e.currentTarget.getBoundingClientRect()
    return e.clientY < r.top + r.height / 2 ? i : i + 1
  }
  const line = <div aria-hidden="true" style={{ height: 2, margin: '-1px 8px', borderRadius: 1, background: 'var(--accent-primary)' }}></div>
  return (
    <div ref={group} data-listed-projects="" role="group" aria-label="This computer's projects" style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
      <div role="presentation" style={GROUP_HEAD}>On this computer</div>
      {!shown.length ? <p style={{ margin: 0, padding: '4px 10px 8px', fontSize: 13, color: 'var(--text-3)' }}>No projects are listed on this computer yet.</p> : null}
      {shown.map((l, i) => (
        <Fragment key={l.path}>
          {drop && drop.at === i && drop.at !== drop.from && drop.at !== drop.from + 1 ? line : null}
          {confirming === l.path ? (
            <div role="alertdialog" aria-label={'Remove ' + l.name} data-project-menu-form=""
              onKeyDown={(e) => { if (e.key === 'Escape') { e.preventDefault(); keep(l.path) } }}
              style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '10px 12px', borderRadius: 10, background: 'var(--surface-sunken)', boxShadow: 'inset 0 0 0 1px var(--border-rule)' }}>
              <span style={{ fontSize: 13, color: 'var(--text-1)' }}>Stop running cards for {l.name} on this computer? The folder and the GitHub board are not touched.</span>
              <span style={{ display: 'flex', gap: 8 }}>
                <PillButton tone="danger" size="sm" disabled={busy} onClick={() => void remove(l.path)}>Remove</PillButton>
                <PillButton tone="neutral" size="sm" disabled={busy} onClick={() => keep(l.path)}>Keep</PillButton>
              </span>
            </div>
          ) : (
            <div data-listed-row=""
              onDragOver={(e) => { if (!drop) return; e.preventDefault(); e.dataTransfer.dropEffect = 'move'; const at = atOf(e, i); if (at !== drop.at) setDrop({ from: drop.from, at }) }}
              onDrop={(e) => { if (!drop) return; e.preventDefault(); const at = atOf(e, i); setDrop(null); move(drop.from, at > drop.from ? at - 1 : at) }}
              style={{ display: 'flex', alignItems: 'center', gap: 2, opacity: drop && drop.from === i ? 0.5 : 1 }}>
              <span draggable={!busy} title="Drag to reorder" aria-hidden="true" data-listed-grip=""
                onDragStart={(e) => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', l.path); const row = e.currentTarget.parentElement; if (row) e.dataTransfer.setDragImage(row, 16, 16); setDrop({ from: i, at: i }) }}
                onDragEnd={() => setDrop(null)}
                style={{ flex: 'none', width: 16, alignSelf: 'stretch', display: 'flex', alignItems: 'center', justifyContent: 'center', color: 'var(--text-3)', cursor: busy ? 'default' : 'grab' }}>
                <GripMark />
              </span>
              <span style={{ flex: 1, minWidth: 0 }}>
                <ProjectRow p={{ key: l.key || l.path, name: l.name, detail: l.problem || l.detail, open: l.problem ? undefined : l.open, layout: l.layout }} path={l.path} on={!!l.key && l.key === project} disabled={!l.key}
                  listedPath={l.path} keyshortcuts="Alt+ArrowUp Alt+ArrowDown Delete Control+C" onPick={() => { if (l.key && onPick) onPick(l.key) }}
                  onKeyDown={(e) => {
                    if (e.altKey && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) { e.preventDefault(); move(i, e.key === 'ArrowUp' ? i - 1 : i + 1) }
                    else if (e.key === 'Delete') { e.preventDefault(); askRemove(l) }
                    else if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'c') { e.preventDefault(); void copy(l) }
                  }} />
              </span>
              <IconButton size={28} label={'Copy the folder path of ' + l.name} title="Copy the folder path" onClick={() => void copy(l)}><CopyMark /></IconButton>
              <IconButton tone="danger" size={28} label={'Remove ' + l.name + ' from this computer'} title="Remove from this computer" disabled={busy} onClick={() => askRemove(l)} />
            </div>
          )}
        </Fragment>
      ))}
      {drop && drop.at === shown.length && drop.from !== shown.length - 1 ? line : null}
      {adding ? (
        <div data-project-menu-form="" style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '8px 8px 4px' }}>
          <TextInput size="md" autoFocus value={folder} onChange={setFolder} placeholder="The project's checkout folder" ariaLabel="The project's checkout folder"
            onKeyDown={(e) => {
              if (e.key === 'Enter') { e.preventDefault(); void add() }
              else if (e.key === 'Escape') { e.preventDefault(); closeAdd() }
            }} />
          <span style={{ display: 'flex', gap: 8 }}>
            <PillButton tone="primary" size="sm" disabled={busy || !folder.trim()} onClick={() => void add()}>Add</PillButton>
            <PillButton tone="neutral" size="sm" disabled={busy} onClick={closeAdd}>Cancel</PillButton>
          </span>
        </div>
      ) : (
        <button type="button" role="menuitem" data-listed-add="" disabled={busy} onClick={() => { setAdding(true); setError(null) }}
          style={{ display: 'flex', alignItems: 'center', gap: 12, minHeight: 40, boxSizing: 'border-box', padding: '6px 12px 6px 26px', border: 0, borderRadius: 10, background: 'transparent', font: 'inherit', fontSize: 13, color: 'var(--accent-primary-ink)', cursor: busy ? 'default' : 'pointer', textAlign: 'left', outline: 'none' }}
          onFocus={(e) => { e.currentTarget.style.boxShadow = 'inset 0 0 0 2px var(--accent-primary)' }} onBlur={(e) => { e.currentTarget.style.boxShadow = 'none' }}>
          + Add a project
        </button>
      )}
      {busy ? <span style={{ padding: '0 10px', fontSize: 12, color: 'var(--text-3)' }}>Saving…</span> : null}
      <span role="status" style={{ padding: note ? '2px 10px 6px' : 0, fontSize: 12, color: 'var(--text-2)' }}>{note}</span>
      {error ? <p role="alert" style={{ margin: 0, padding: '2px 10px 6px', fontSize: 12, color: 'var(--state-danger)' }}>{error}</p> : null}
    </div>
  )
}
const TO_ADD = '\u0000add'
const TO_KEEP = '\u0000keep'
function PanelClose({ onClose }: { onClose: () => void }) {
  const [lit, setLit] = useState(false)
  return (
    <button type="button" aria-label="Close" title="Close" tabIndex={-1} onClick={onClose}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)}
      style={{ marginLeft: 'auto', width: 32, height: 32, display: 'flex', alignItems: 'center', justifyContent: 'center', border: 0, borderRadius: 8, background: lit ? 'var(--surface-hover)' : 'transparent', color: lit ? 'var(--text-1)' : 'var(--text-3)', cursor: 'pointer', transition: 'var(--transition-wash)' }}>
      <CloseMark size={11} />
    </button>
  )
}
/** A board's row. `path`, for one of this computer's projects, is drawn whole under the quieter line, breaking anywhere rather than cut, since a folder path has no spaces to fold at; that row's quieter line, the board's address, wraps the same way. */
function ProjectRow({ p, on, onPick, onKeyDown, listedPath, keyshortcuts, path, disabled = false }: { p: BoardProject; on: boolean; onPick: () => void; onKeyDown?: (e: ReactKeyboardEvent<HTMLButtonElement>) => void; listedPath?: string; keyshortcuts?: string; path?: string; disabled?: boolean }) {
  const [lit, setLit] = useState(false)
  const [ring, setRing] = useState(false)
  // A tooltip only when the name or its line is cut: measured on pointer entry.
  const nameCut = useClipped<HTMLSpanElement>(p.name), detailCut = useClipped<HTMLSpanElement>(p.detail)
  return (
    <button type="button" role="menuitemradio" aria-checked={on} aria-disabled={disabled || undefined} aria-keyshortcuts={keyshortcuts} data-listed-path={listedPath} title={nameCut.title || detailCut.title} onClick={disabled ? undefined : onPick} onKeyDown={onKeyDown}
      onPointerEnter={() => { nameCut.onPointerEnter(); detailCut.onPointerEnter() }}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)}
      onFocus={(e) => { setLit(true); setRing(!!(e.currentTarget.matches && e.currentTarget.matches(':focus-visible'))) }} onBlur={() => { setLit(false); setRing(false) }}
      style={{ display: 'flex', alignItems: 'center', gap: 12, width: '100%', minHeight: PROJECT_MENU.row, boxSizing: 'border-box', textAlign: 'left', border: 0, borderRadius: 10, padding: '6px 12px 6px 8px', background: on ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', cursor: disabled ? 'default' : 'pointer', outline: 'none', boxShadow: ring ? 'inset 0 0 0 2px var(--accent-primary)' : lit && !on ? 'inset 0 0 0 1px var(--border-rule)' : 'none', transition: 'var(--transition-wash-tracking)' }}>
      <span aria-hidden="true" style={{ flex: 'none', width: PROJECT_MENU.tile, height: PROJECT_MENU.tile, borderRadius: 8, display: 'flex', alignItems: 'center', justifyContent: 'center', background: on ? 'var(--accent-primary-wash)' : 'var(--surface-sunken)', color: on ? 'var(--accent-primary-ink)' : 'var(--text-2)', boxShadow: on ? 'none' : 'inset 0 0 0 1px var(--border-rule)', fontSize: 14, fontWeight: 700 }}>{p.mark || <ProjectIcon layout={p.layout} />}</span>
      <span style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column', gap: 2 }}>
        <span ref={nameCut.ref} style={{ fontSize: 14, fontWeight: on ? 600 : 500, color: 'var(--text-1)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{p.name}</span>
        {p.detail || p.open != null ? (
          <span style={{ display: 'flex', flexWrap: path ? 'wrap' : 'nowrap', columnGap: path ? 10 : 0, minWidth: 0, fontSize: 12, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>
            {p.detail ? <span ref={detailCut.ref} style={path ? { minWidth: 0, whiteSpace: 'normal', overflowWrap: 'anywhere' } : { minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{path ? <SlashBreaks text={p.detail} /> : p.detail}</span> : null}
            {p.open != null ? <span style={{ flex: 'none', fontVariantNumeric: 'tabular-nums' }}>{p.detail && !path ? <span aria-hidden="true" style={{ padding: '0 5px' }}>·</span> : null}{p.open + ' open'}</span> : null}
          </span>
        ) : null}
        {path ? <span data-listed-folder="" style={{ fontSize: 12, color: 'var(--text-3)', overflowWrap: 'anywhere' }}><SlashBreaks text={path} /></span> : null}
      </span>
      <span aria-hidden="true" style={{ flex: 'none', width: 14, display: 'flex', justifyContent: 'center', color: 'var(--accent-primary)' }}>{on ? <Check /> : null}</span>
    </button>
  )
}

/** The brand button and its sliding side menu for the app header's top left. Its words are the shown project's name, so the board draws no title of its own; it takes the header's free width and is cut with an ellipsis, with a tooltip only when cut. The slide, the dimming, the width drag, grouping and keyboard are all built in. */
export function ProjectMenu({ projects = [], project, onProject, name = 'Knowledge Network Code', mark, label = 'Projects', manage }: { projects?: BoardProject[]; project?: string; onProject?: (key: string) => void; name?: string; mark?: ReactNode; label?: string; manage?: ProjectMenuManage }) {
  const M = PROJECT_MENU
  const root = useRef<HTMLDivElement>(null), trigger = useRef<HTMLButtonElement>(null), panel = useRef<HTMLDivElement>(null)
  const [open, setOpen] = useState(false)
  const [mounted, setMounted] = useState(false)
  const [out, setOut] = useState(false)
  const [box, setBox] = useState<{ left: number; top: number; width: number; height: number } | null>(null)
  const [lit, setLit] = useState(false)
  const byKey = useRef(false)
  const shown = projects.some((p) => p.key === project) ? project : projects[0] && projects[0].key
  const current = projects.find((p) => p.key === shown)
  // The side menu's room: below the header, across the app shell. The clip is absolute inside the brand's own box, so it moves with the page in the same frame.
  const measure = useCallback(() => {
    const r = root.current
    if (!r) return
    const head = (r.closest('[data-app-header]') || r.parentElement) as HTMLElement | null
    const shell = r.closest('[data-app-shell]') as HTMLElement | null
    const me = r.getBoundingClientRect(), hb = head ? head.getBoundingClientRect().bottom : me.bottom
    const s = shell ? shell.getBoundingClientRect() : { left: 0, width: document.documentElement.clientWidth, bottom: window.innerHeight }
    setBox({ left: s.left - me.left, top: hb - me.top, width: s.width, height: Math.max(0, s.bottom - hb) })
  }, [])
  useEffect(() => {
    if (!mounted) return
    window.addEventListener('resize', measure)
    return () => window.removeEventListener('resize', measure)
  }, [mounted, measure])
  useLayoutEffect(() => {
    if (open) {
      measure()
      setMounted(true)
      // Two frames: the first paints it hidden, the second starts the slide from there.
      let f2 = 0
      const f1 = requestAnimationFrame(() => { f2 = requestAnimationFrame(() => setOut(true)) })
      return () => { cancelAnimationFrame(f1); cancelAnimationFrame(f2) }
    }
    setOut(false)
  }, [open, measure])
  // Unmount once the slide back has ended; a timer too, as a transition can be skipped.
  useEffect(() => {
    if (open || !mounted) return
    const p = panel.current
    // Only the panel's own slide ends it: a row's hover wash ending inside it bubbles a transitionend too.
    const done = (e?: TransitionEvent) => { if (!e || (e.target === p && e.propertyName === 'transform')) setMounted(false) }
    const ms = p ? parseFloat(getComputedStyle(p).transitionDuration) * 1000 || 0 : 0
    const t = setTimeout(() => done(), ms + 60)
    if (p) p.addEventListener('transitionend', done)
    return () => { clearTimeout(t); if (p) p.removeEventListener('transitionend', done) }
  }, [open, mounted])
  const close = (refocus: boolean) => { setOpen(false); if (refocus && trigger.current) trigger.current.focus() }
  useEffect(() => {
    if (!open) return
    const down = (e: MouseEvent) => { if (root.current && !root.current.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => {
      // A field or a question inside the menu answers its own Escape, and Tab moves within it.
      const inForm = !!(document.activeElement && document.activeElement.closest && document.activeElement.closest('[data-project-menu-form]'))
      if (e.key === 'Escape' && !e.defaultPrevented) { e.preventDefault(); close(true) }
      else if (e.key === 'Tab' && !inForm && panel.current && panel.current.contains(document.activeElement)) setOpen(false)
    }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  // Focus goes in once the panel exists, without scrolling anything.
  useEffect(() => {
    if (!open || !mounted || !panel.current) return
    const first = byKey.current ? (panel.current.querySelector<HTMLElement>('[aria-checked="true"]') || panel.current.querySelector<HTMLElement>('[role="menuitemradio"]')) : null
    ;(first || panel.current).focus({ preventScroll: true })
  }, [open, mounted])
  const moveIn = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    // A field or a question in the menu keeps its own keys: Home and End move the caret there.
    if (e.defaultPrevented || !panel.current || (e.target as Element).closest('[data-project-menu-form]')) return
    const rows = Array.from(panel.current.querySelectorAll<HTMLElement>('[role="menuitemradio"], [role="menuitem"]:not(:disabled)'))
    const i = rows.indexOf(document.activeElement as HTMLElement)
    let n = -1
    if (e.key === 'ArrowDown') n = (i + 1) % rows.length
    else if (e.key === 'ArrowUp') n = i < 0 ? rows.length - 1 : (i - 1 + rows.length) % rows.length
    else if (e.key === 'Home') n = 0
    else if (e.key === 'End') n = rows.length - 1
    if (n < 0 || !rows[n]) return
    e.preventDefault(); rows[n].focus()
  }
  // `chosen` is what the person dragged to (stored); the drawn width is it clamped to this shell, so a narrow moment never rewrites their choice.
  const [chosen, setChosen] = useState(() => ProjectStore.readWidth() ?? M.width)
  const [drag, setDrag] = useState<number | null>(null)
  const span = (v: number) => Math.min(M.maxWidth, Math.max(M.minWidth, v))
  const cap = box ? Math.max(M.minWidth, Math.floor(box.width * 0.86)) : M.maxWidth
  const drawn = Math.min(cap, span(drag != null ? drag : chosen))
  const resize: ProjectMenuResize = {
    onDrag: (d) => setDrag(span(Math.min(cap, span(chosen)) + d)),
    onDragEnd: (d) => { if (d !== 0) { const v = span(Math.min(cap, span(chosen)) + d); setChosen(v); ProjectStore.writeWidth(v) } setDrag(null) },
    onReset: () => { setChosen(M.width); setDrag(null); ProjectStore.writeWidth(null) },
    now: drawn, min: M.minWidth, max: Math.min(cap, M.maxWidth),
  }
  const pick = (key: string) => { close(true); if (onProject) onProject(key) }
  const slideIn = 'transform var(' + M.enter + ') var(' + M.enterEase + ')'
  const slideOut = 'transform var(' + M.leave + ') var(' + M.leaveEase + ')'
  const fadeIn = 'opacity var(' + M.enter + ') var(' + M.enterEase + ')'
  const fadeOut = 'opacity var(' + M.leave + ') var(' + M.leaveEase + ')'
  const tip = current ? 'Showing ' + current.name + '. Switch project' : 'Switch project'
  const words = current ? current.name : name
  const brandCut = useClipped<HTMLSpanElement>(words)
  return (
    <div ref={root} data-project-menu-root="" style={{ position: 'relative', flex: '0 1 auto', minWidth: 0, display: 'flex', alignItems: 'center' }}>
      <button ref={trigger} type="button" title={brandCut.title} onPointerEnter={brandCut.onPointerEnter} aria-label={tip} aria-haspopup="menu" aria-expanded={open}
        onPointerDown={() => { byKey.current = false }} onClick={(e) => { if (e.detail === 0) byKey.current = true; setOpen((o) => !o) }}
        onKeyDown={(e) => { if (e.key === 'ArrowDown' && !open) { e.preventDefault(); byKey.current = true; setOpen(true) } }}
        onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
        style={{ display: 'flex', alignItems: 'center', gap: 9, minWidth: 0, boxSizing: 'border-box', height: M.trigger, margin: '0 -8px', padding: '0 8px', border: 0, borderRadius: 10, background: open ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 14, fontWeight: 600, cursor: 'pointer', whiteSpace: 'nowrap', transition: 'var(--transition-wash)' }}>
        {current ? <span aria-hidden="true" style={{ display: 'flex', color: 'var(--accent-primary)' }}><ProjectIcon layout={current.layout} /></span> : (mark || <span aria-hidden="true" style={{ width: 16, height: 16, borderRadius: 4, border: '2px solid var(--accent-primary)', boxSizing: 'border-box' }}></span>)}
        <span ref={brandCut.ref} style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{words}</span>
      </button>
      {mounted && box ? (
        <div data-project-menu-clip="" style={{ position: 'absolute', left: box.left, top: box.top, width: box.width, height: box.height, zIndex: 7, overflow: 'hidden', pointerEvents: out ? 'auto' : 'none' }}>
          <div aria-hidden="true" data-project-menu-scrim="" onMouseDown={() => close(false)}
            style={{ position: 'absolute', inset: 0, background: 'var(--scrim)', opacity: out ? M.scrim : 0, transition: out ? fadeIn : fadeOut }}></div>
          <ProjectMenuPanel panelRef={panel} projects={projects} project={shown} onPick={pick} onClose={() => close(true)} width={drawn} resize={resize} slide={out ? 1 : 0} label={label} transition={out ? slideIn : slideOut} onKeyDown={moveIn} manage={manage} />
        </div>
      ) : null}
    </div>
  )
}

/** The board's sideways bar, drawn by the frame over the columns' foot: the system bar's look, arrows and clock, so a bar can overlap the cards where a browser's own cannot. `hit` 12 is each end arrow's square and the gutter a classic bar had; `rest` 4 and `near` 7 are its two widths; `inset` 2 is its air from the edges; `min` 32 is the shortest thumb a pointer can catch; `flash` 900 is the ms a scroll keeps it up; `step` 40 is the px an arrow press scrolls; `hold` 350 and `repeat` 40 are the ms before and between repeats while an arrow is held. Hidden at rest, shown while the pointer is over the row, and widened with its arrows near the bottom or while dragged. A press beside the thumb does nothing; only a drag or an arrow moves the board. */
export const SIDEWAYS_BAR = { hit: 12, rest: 4, near: 7, inset: 2, min: 32, flash: 900, step: 40, hold: 350, repeat: 40 }

/* the system's arrowheads: the same paths and stroke as the -webkit-scrollbar-button images in tokens/base.css (#c8bfaf, re-derived there); change both together */
function BarArrow({ dir, vertical }: { dir: number; vertical?: boolean }) {
  const d = vertical ? (dir < 0 ? 'M2.4 7.8L6 4.2l3.6 3.6' : 'M2.4 4.2L6 7.8l3.6-3.6') : (dir < 0 ? 'M7.8 2.4L4.2 6l3.6 3.6' : 'M4.2 2.4L7.8 6l-3.6 3.6')
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="#c8bfaf" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block' }}>
      <path d={d} />
    </svg>
  )
}
/* A wheel turn in px. Firefox reports a mouse wheel in LINES (deltaMode 1) and some devices in PAGES (2); read as px, one notch would move about 3px. */
function wheelPx(delta: number, mode: number, page: number): number { return delta * (mode === 1 ? 16 : mode === 2 ? page : 1) }

/** The drawn sideways bar: a strip at the frame's bottom over the columns' foot, hidden at rest. Every paint is a style write from its own listeners, never a render, so a scroll or a pointer move never re-renders the board; pointer moves, scrolls and resizes only queue one paint a frame, and each paint reads the layout once. */
function SidewaysBar({ row }: { row: RefObject<HTMLElement | null> }) {
  const track = useRef<HTMLDivElement | null>(null), thumb = useRef<HTMLDivElement | null>(null), back = useRef<HTMLDivElement | null>(null), fwd = useRef<HTMLDivElement | null>(null)
  useLayoutEffect(() => {
    const r = row.current, tr = track.current, th = thumb.current, ab = back.current, af = fwd.current, frame = tr && tr.parentElement
    if (!r || !tr || !th || !ab || !af || !frame) return
    const S = SIDEWAYS_BAR
    let inside = false, near = false, drag: { x: number; left: number } | null = null, flash = false, timer: ReturnType<typeof setTimeout> | undefined, rep: ReturnType<typeof setTimeout> | undefined, len = 0, w = 0, over = 0, raf = 0
    let lit: HTMLDivElement | null = null, held: HTMLDivElement | null = null, at: { x: number; y: number; t: EventTarget | null } | null = null
    const queue = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; sync() }) }
    const sync = () => {
      if (at) {
        const b = r.getBoundingClientRect()
        inside = at.x >= b.left && at.x <= b.right && at.y >= b.top && at.y <= b.bottom
        near = inside && at.y >= b.bottom - S.hit - 4
        const t = at.t as Node | null
        lit = t && ab.contains(t) ? ab : t && af.contains(t) ? af : null
      }
      over = r.scrollWidth - r.clientWidth
      if (over <= 1) { tr.style.display = 'none'; return }
      tr.style.display = 'block'
      /* the arrows' squares are reserved always, painted only near, as the system bar's buttons */
      len = tr.clientWidth - 2 * S.hit - 2 * S.inset
      w = Math.max(S.min, len * r.clientWidth / r.scrollWidth)
      const big = near || !!drag || !!held, shown = inside || big || flash
      th.style.width = w + 'px'
      th.style.height = (big ? S.near : S.rest) + 'px'
      th.style.transform = 'translateX(' + (S.hit + S.inset + (len - w) * r.scrollLeft / over) + 'px)'
      th.style.opacity = shown ? '1' : '0'
      tr.style.background = big ? 'var(--surface-hover)' : 'transparent'
      tr.style.pointerEvents = shown ? 'auto' : 'none'
      for (const el of [ab, af]) {
        el.style.opacity = big ? '1' : '0'
        el.style.background = big && (lit === el || held === el) ? 'var(--surface-press)' : 'transparent'
      }
    }
    const move = (e: PointerEvent) => { at = { x: e.clientX, y: e.clientY, t: e.target }; queue() }
    const leave = () => { at = null; inside = false; near = false; lit = null; queue() }
    const scrolled = () => { flash = true; clearTimeout(timer); timer = setTimeout(() => { flash = false; queue() }, S.flash); queue() }
    /* a press on the bar is the bar's: it never selects, pans a column or counts as the background */
    const mine = (e: Event) => e.stopPropagation()
    /* the bar lies over the columns, so a wheel or swipe on it would scroll nothing: hand it to the row. Either axis moves the board sideways, as a wheel over a sideways bar always has. */
    const wheel = (e: WheelEvent) => {
      const d = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY
      if (!d) return
      e.preventDefault(); r.scrollLeft += wheelPx(d, e.deltaMode, r.clientWidth)
    }
    const stopHold = () => { clearTimeout(rep); clearInterval(rep); rep = undefined; if (held) { held = null; queue() } }
    const grab = (e: PointerEvent) => {
      if (e.button !== 0) return
      e.preventDefault(); e.stopPropagation()
      const t = e.target as Node
      const arrow = ab.contains(t) ? ab : af.contains(t) ? af : null
      if (arrow) {
        const d = arrow === ab ? -1 : 1
        held = arrow; arrow.setPointerCapture(e.pointerId)
        const nudge = () => { const was = r.scrollLeft; r.scrollLeft += d * S.step; if (r.scrollLeft === was) stopHold() }
        nudge()
        rep = setTimeout(() => { if (held) rep = setInterval(nudge, S.repeat) }, S.hold)
        queue(); return
      }
      /* the thumb is 4 to 7px tall in a 12px strip: a press anywhere in the strip ABOVE OR BELOW it still takes it, or a near miss would do nothing. Beside it, nothing. */
      const b = th.getBoundingClientRect()
      if (e.clientX < b.left || e.clientX > b.right) return
      drag = { x: e.clientX, left: r.scrollLeft }; tr.setPointerCapture(e.pointerId); queue()
    }
    const pull = (e: PointerEvent) => { if (drag && len > w) r.scrollLeft = drag.left + (e.clientX - drag.x) * over / (len - w) }
    const drop = () => { if (!drag) return; drag = null; queue() }
    /* a held arrow or a drag ends when the window loses focus, even with no pointerup */
    const lost = () => { stopHold(); drop() }
    frame.addEventListener('pointermove', move)
    frame.addEventListener('pointerleave', leave)
    r.addEventListener('scroll', scrolled, { passive: true })
    tr.addEventListener('pointerdown', grab)
    tr.addEventListener('mousedown', mine); tr.addEventListener('click', mine)
    tr.addEventListener('wheel', wheel, { passive: false })
    tr.addEventListener('pointermove', pull); tr.addEventListener('pointerup', drop); tr.addEventListener('pointercancel', drop); tr.addEventListener('lostpointercapture', drop)
    for (const el of [ab, af]) { el.addEventListener('pointerup', stopHold); el.addEventListener('pointercancel', stopHold); el.addEventListener('lostpointercapture', stopHold) }
    window.addEventListener('blur', lost)
    const ro = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(queue)
    if (ro) { ro.observe(r); ro.observe(tr) }
    const mo = typeof MutationObserver === 'undefined' ? null : new MutationObserver(queue)
    if (mo) mo.observe(r, { childList: true })
    sync()
    return () => {
      clearTimeout(timer); clearTimeout(rep); clearInterval(rep); if (raf) cancelAnimationFrame(raf)
      window.removeEventListener('blur', lost)
      frame.removeEventListener('pointermove', move); frame.removeEventListener('pointerleave', leave)
      r.removeEventListener('scroll', scrolled)
      tr.removeEventListener('pointerdown', grab); tr.removeEventListener('mousedown', mine); tr.removeEventListener('click', mine)
      tr.removeEventListener('wheel', wheel)
      tr.removeEventListener('pointermove', pull); tr.removeEventListener('pointerup', drop); tr.removeEventListener('pointercancel', drop); tr.removeEventListener('lostpointercapture', drop)
      for (const el of [ab, af]) { el.removeEventListener('pointerup', stopHold); el.removeEventListener('pointercancel', stopHold); el.removeEventListener('lostpointercapture', stopHold) }
      if (ro) ro.disconnect(); if (mo) mo.disconnect()
    }
  }, [row])
  const S = SIDEWAYS_BAR
  const end: CSSProperties = { position: 'absolute', bottom: 0, width: S.hit, height: S.hit, opacity: 0, touchAction: 'none' }
  return (
    <div ref={track} aria-hidden="true" data-board-bar="" style={{ display: 'none', position: 'absolute', left: 0, right: 0, bottom: 0, height: S.hit, zIndex: 3, pointerEvents: 'none', touchAction: 'none' }}>
      <div ref={back} style={{ ...end, left: 0 }}><BarArrow dir={-1} /></div>
      <div ref={thumb} style={{ position: 'absolute', left: 0, bottom: S.inset, height: S.rest, borderRadius: 999, background: 'var(--bark-300)', opacity: 0 }} />
      <div ref={fwd} style={{ ...end, right: 0 }}><BarArrow dir={1} /></div>
    </div>
  )
}

/** The refresh mark, drawn: a three-quarter circle and its arrowhead. 14px, 1.5 stroke. */
export function RefreshMark({ size = 14 }: { size?: number }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 14 14" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block', flexShrink: 0 }}>
      <path d="M11.8 7A4.8 4.8 0 1 1 10.4 3.6" />
      <path d="M11 1.6v2.6H8.4" />
    </svg>
  )
}

/** The board's refresh: a raised, bordered button with the mark and "Refresh", in the title row's right end, away from the filters so it never reads as one. While a read is on its way the mark becomes the system's spinner and the button is disabled; the label does not change, so nothing moves. `updated` is the read time as the host words it, drawn quiet just before the button where the meta line used to carry it. */
export function RefreshButton({ busy = false, onClick, title = 'Read the board from GitHub again', updated }: { busy?: boolean; onClick?: () => void; title?: string; updated?: string }) {
  const [lit, setLit] = useState(false)
  const button = (
    <button type="button" onClick={onClick} disabled={busy} title={title} aria-busy={busy || undefined}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'inline-flex', alignItems: 'center', gap: 7, boxSizing: 'border-box', minHeight: 32, padding: '6px 12px', borderRadius: 'var(--radius-md)', border: '1px solid ' + (lit && !busy ? 'var(--border-strong)' : 'var(--border-rule)'), background: lit && !busy ? 'var(--surface-hover-raised)' : 'var(--surface-raised)', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 13, fontWeight: 500, cursor: busy ? 'default' : 'pointer', whiteSpace: 'nowrap' }}>
      <span style={{ width: 14, height: 14, display: 'flex', alignItems: 'center', justifyContent: 'center', color: 'var(--text-2)' }}>{busy ? <Spinner size={13} /> : <RefreshMark />}</span>
      Refresh
    </button>
  )
  if (!updated) return button
  return (
    <span data-refresh-updated="" style={{ display: 'inline-flex', alignItems: 'center', gap: 10 }}>
      <span style={{ fontSize: 12.5, color: 'var(--text-3)', fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap', userSelect: 'text', WebkitUserSelect: 'text' }}>{busy ? 'reading…' : 'updated ' + updated}</span>
      {button}
    </span>
  )
}

/** A column's count: the number, or "3 of 12" while a filter is on. The same pill as the bell list's count (the mono figure sat off-centre): UI font, flex-centred, figures dropped onto the centre by `DIGIT_DROP`. */
export function ColumnCount({ count, matches }: { count: number; matches?: number }) {
  const text = matches == null ? String(count) : matches + ' of ' + count
  return <span data-column-count="" style={{ flex: 'none', boxSizing: 'border-box', minWidth: 20, height: 18, padding: '0 6px', paddingTop: DIGIT_DROP, borderRadius: 9, background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontFamily: 'var(--font-ui)', fontSize: 11, fontWeight: 600, lineHeight: 1, whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>{text}</span>
}

/** What a column can be sorted by: a SORT is a TEMPORARY VIEW in the app, remembered on this
 *  computer and never written to GitHub. No sort (`'own'`) is GitHub's order and the default; it is
 *  NOT a choice row (while sorted, the menu's last row "clear sort" clears it). `created`: by when
 *  the card was made on GitHub (`createdAt`). `updated`: most recently updated first (`updatedAt`).
 *  Picking the sort already on flips it. A sort value is the key, newest first (`'created'`), or the
 *  key and `:asc`, oldest first (`'created:asc'`); `down` and `up` are the directions in words. The
 *  first pick is always newest first. `own` has no direction. A card with no value goes last. */
export interface ColumnSortDef { key: string; label: string; down: string; up: string }
export const COLUMN_SORTS: ColumnSortDef[] = [
  { key: 'created', label: 'created', down: 'newest first', up: 'oldest first' },
  { key: 'updated', label: 'last updated', down: 'most recent first', up: 'least recent first' },
]
/* `own` is no sort: GitHub's order. It is not a menu row: "clear sort", the menu's last row while sorted, returns to it */
const OWN: ColumnSortDef = { key: 'own', label: '', down: '', up: '' }
const sortOf = (key: string): ColumnSortDef => COLUMN_SORTS.find((s) => s.key === key) || OWN

/** A sort value read apart: `{ key, asc }`. Unknown keys read as `own`. */
export function ParseColumnSort(sort?: string): { key: string; asc: boolean } {
  const [k, d] = String(sort || 'own').split(':')
  const s = sortOf(k)
  return { key: s.key, asc: s.key !== 'own' && d === 'asc' }
}

/** The value a pick of `key` gives while `sort` is on: the same key flips, another starts newest first. */
export function NextColumnSort(sort: string | undefined, key: string): string {
  const cur = ParseColumnSort(sort)
  if (key === 'own') return 'own'
  if (key !== cur.key) return key
  return cur.asc ? key : key + ':asc'
}

/** The sort, as code: a NEW array of the column's cards in `sort` order; `cards` is never touched.
 *  Stable, so equal cards keep GitHub's order. Pass the cards in GitHub's order every time. Each
 *  card needs `createdAt` (for `created`) and `updatedAt` (for `updated`), GitHub's ISO times or ms. */
export function SortColumnCards<T extends { createdAt?: string | number | null; updatedAt?: string | number | null }>(cards: T[], sort?: string): T[] {
  const list = (cards || []).slice()
  const { key, asc } = ParseColumnSort(sort)
  if (key === 'own' || list.length < 2) return list
  const time = (f: 'createdAt' | 'updatedAt') => (c: T) => { const raw = c ? c[f] : null; const t = raw != null ? new Date(raw).getTime() : NaN; return isNaN(t) ? null : t }
  const v = key === 'created' ? time('createdAt') : key === 'updated' ? time('updatedAt') : null
  if (!v) return list
  return list
    .map((c, i) => ({ c, i, k: v(c) }))
    .sort((a, b) => {
      if (a.k == null || b.k == null) return (a.k == null ? 1 : 0) - (b.k == null ? 1 : 0) || a.i - b.i
      return (asc ? a.k - b.k : b.k - a.k) || a.i - b.i
    })
    .map((x) => x.c)
}

/** A column's sort is remembered on this computer, per board and column: `read(board)` gives
 *  `{ [columnKey]: sortKey }`, `write(board, map)` keeps it. `board` is any stable id the host has
 *  (the project's node id). A sort key this build does not know reads as `own`. localStorage; a
 *  browser that refuses it just forgets. */
export const COLUMN_SORT_STORE_KEY = 'kn-code.column-sort.'
export const ColumnSortStore = {
  read(board: string): Record<string, string> {
    try {
      const m = JSON.parse(localStorage.getItem(COLUMN_SORT_STORE_KEY + board) || '{}')
      const out: Record<string, string> = {}
      for (const k in m) { const p = ParseColumnSort(m[k]); if (p.key !== 'own') out[k] = p.asc ? p.key + ':asc' : p.key }
      return out
    } catch { return {} }
  },
  write(board: string, map: Record<string, string>) {
    try {
      const out: Record<string, string> = {}
      for (const k in map || {}) if (map[k] && map[k] !== 'own') out[k] = map[k]
      localStorage.setItem(COLUMN_SORT_STORE_KEY + board, JSON.stringify(out))
    } catch { /* forgets */ }
  },
}

/** The sort button's numbers. Chosen: `button` 24 (the small pill's height, inside the 40px
 *  title), `menu` 216 (the menu's width only outside a column: in one it takes the cards' width),
 *  `drop` 4 (the menu's air under the column title). */
export const COLUMN_SORT_METRICS = { button: 24, menu: 216, drop: 4 }

/** The sort button in a column's title, just before its count: the bell list's sort mark, no words,
 *  so the title never changes width. While sorted, its menu ends with "clear sort" (`SortClear`).
 *  Quiet at rest (`--text-3`), `--text-1` under the pointer; while a sort is on it takes the pill's
 *  ON state (moss ring, wash, ink) and its tooltip names the sort. Opens a menu of `COLUMN_SORTS`,
 *  the current one ticked (none while unsorted); a pick closes it and focus returns to the button.
 *  Focus moves into the menu on open (the ticked row, else the first); ↑ ↓ move, Tab closes it and
 *  moves on. Esc closes it alone (preventDefault: the board's Esc must not also shrink the grown card). */
export function ColumnSortButton({ sort = 'own', onSort, column }: { sort?: string; onSort?: (sort: string) => void; column?: string }) {
  const [open, setOpen] = useState(false)
  const [lit, setLit] = useState(false)
  const box = useRef<HTMLDivElement>(null)
  const p = ParseColumnSort(sort)
  const cur = sortOf(p.key)
  const on = cur.key !== 'own'
  const way = on ? (p.asc ? cur.up : cur.down) : ''
  const trigger = useRef<HTMLButtonElement>(null)
  /* Close, and give focus back to the button: a picked row unmounts with the menu, and focus on a removed element falls to the page. */
  const close = () => { setOpen(false); trigger.current?.focus() }
  useEffect(() => {
    if (!open) return
    const down = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); close() }
      // Tab leaves the menu and closes it; the focus moves on as Tab would.
      else if (e.key === 'Tab' && box.current && box.current.contains(document.activeElement)) setOpen(false)
    }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    const first = box.current?.querySelector<HTMLElement>('[role="menuitemradio"][aria-checked="true"]') || box.current?.querySelector<HTMLElement>('[role="menuitemradio"]')
    if (first) first.focus({ preventScroll: true })
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  /* The menu lies over the cards' own column: measured on open, it takes the cards' left edge and width exactly, and starts `COLUMN_SORT_METRICS.drop` under the title. Outside a column it falls back to the button. */
  const [place, setPlace] = useState<{ left: number; width: number; top: number } | null>(null)
  useLayoutEffect(() => {
    if (!open) { setPlace(null); return }
    const el = box.current, sec = el?.closest('section'), well = sec?.querySelector<HTMLElement>('[data-column-scroll]')
    if (!el || !sec || !well) return
    const b = el.getBoundingClientRect(), w = well.getBoundingClientRect(), st = getComputedStyle(well)
    const left = w.left + well.clientLeft + parseFloat(st.paddingLeft), width = well.clientWidth - parseFloat(st.paddingLeft) - parseFloat(st.paddingRight)
    setPlace({ left: left - b.left, width, top: sec.getBoundingClientRect().top + BOARD_METRICS.head + COLUMN_SORT_METRICS.drop - b.top })
  }, [open])
  const tip = on ? 'Sorted by ' + cur.label + ', ' + way + '. Only your view: GitHub’s order is unchanged.' : 'Sort ' + (column ? column : 'this column')
  const clearTip = 'Clear the sort'
  const moveIn = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return
    e.preventDefault()
    const rows = Array.from(box.current?.querySelectorAll<HTMLElement>('[role="menuitemradio"], [role="menuitem"]') ?? [])
    const i = rows.indexOf(document.activeElement as HTMLElement)
    const n = rows[(i + (e.key === 'ArrowDown' ? 1 : -1) + rows.length) % rows.length]
    n?.focus()
  }
  return (
    <div ref={box} data-column-sort="" style={{ position: 'relative', flex: 'none', display: 'flex', alignItems: 'center' }}>
      <button ref={trigger} type="button" title={tip} aria-label={tip} aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen((o) => !o)}
        onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
        style={{ boxSizing: 'border-box', width: COLUMN_SORT_METRICS.button, height: COLUMN_SORT_METRICS.button, padding: 0, borderRadius: 999, display: 'flex', alignItems: 'center', justifyContent: 'center', border: '1px solid ' + (on ? 'var(--moss-400)' : 'transparent'), background: on ? 'var(--accent-primary-wash)' : lit || open ? 'var(--surface-hover)' : 'transparent', color: on ? 'var(--accent-primary-ink)' : lit || open ? 'var(--text-1)' : 'var(--text-3)', cursor: 'pointer', transition: 'var(--transition-wash)' }}>
        <SortMark newest={!p.asc} />
      </button>
      {open ? (
        <div role="menu" aria-label={'Sort ' + (column || 'this column')} onKeyDown={moveIn} style={{ position: 'absolute', ...(place ? { top: place.top, left: place.left, width: place.width } : { top: 'calc(100% + 6px)', right: 0, width: COLUMN_SORT_METRICS.menu }), zIndex: 6, boxSizing: 'border-box', padding: 4, background: 'var(--surface-raised)', border: '1px solid var(--border-strong)', borderRadius: 12, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)' }}>
          {COLUMN_SORTS.map((s) => <SortRow key={s.key} s={s} on={s.key === cur.key} asc={s.key === cur.key && p.asc} onPick={() => { close(); onSort?.(NextColumnSort(sort, s.key)) }} />)}
          {on ? <SortClear title={clearTip} onClear={() => { close(); onSort?.('own') }} /> : null}
        </div>
      ) : null}
    </div>
  )
}

/* The clear-sort mark: the sort mark's lines with a cross where its arrow is, so it reads as "no sort" and never as closing the column. The lines are quiet like the mark at rest; the cross is red (`--berry-600`), so the clear reads at a glance. */
export function SortClearMark() {
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block' }}>
      <path d="M1.5 3h5M1.5 6h3.6M1.5 9h2.2" />
      <path d="M7.6 6.6l3 3M10.6 6.6l-3 3" stroke="var(--berry-600)" />
    </svg>
  )
}

/* "Clear sort", the menu's last row, shown only while the column is sorted, under a hairline, the way the filter menus end with "clear labels". Laid on the sort rows' own grid: `SortClearMark` in their 14px dot column, so "clear sort" starts where the sort names above it start. One line, no hint. */
function SortClear({ title, onClear }: { title: string; onClear: () => void }) {
  const [lit, setLit] = useState(false)
  return (
    <button type="button" role="menuitem" data-column-sort-clear="" title={title} onClick={onClear}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', columnGap: 8, alignItems: 'center', width: '100%', boxSizing: 'border-box', marginTop: 4, textAlign: 'left', border: 0, borderTop: '1px solid var(--border-hair)', borderRadius: '0 0 7px 7px', padding: '8px 8px 7px', background: lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', fontSize: 12.5, color: 'var(--text-1)', cursor: 'pointer', outline: 'none' }}>
      <span style={{ display: 'flex', justifyContent: 'center', color: 'var(--text-3)' }}><SortClearMark /></span>
      <span>clear sort</span>
    </button>
  )
}

/* A row's second line: what it does now. The ticked row says what a pick does NEXT, so the flip is discoverable; an unticked row says where it starts. */
function SortRow({ s, on, asc, onPick }: { s: ColumnSortDef; on: boolean; asc: boolean; onPick: () => void }) {
  const [lit, setLit] = useState(false)
  const hint = on ? (asc ? s.up : s.down) + '; pick again for ' + (asc ? s.down : s.up) : s.down
  return (
    <button type="button" role="menuitemradio" aria-checked={on} onClick={onPick}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', columnGap: 8, rowGap: 1, alignItems: 'baseline', width: '100%', textAlign: 'left', border: 0, borderRadius: 7, padding: '6px 8px', background: lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', cursor: 'pointer', outline: 'none' }}>
      <span aria-hidden="true" style={{ alignSelf: 'center', width: 6, height: 6, justifySelf: 'center', borderRadius: 999, background: on ? 'var(--accent-primary)' : 'transparent' }}></span>
      <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, fontSize: 12.5, fontWeight: on ? 600 : 400, color: 'var(--text-1)' }}>{s.label}{on ? <span style={{ color: 'var(--accent-primary-ink)' }}><SortMark newest={!asc} /></span> : null}</span>
      <span></span>
      <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{hint}</span>
    </button>
  )
}

/** Bring a card into view: pass the card's own element; the helper finds its column's scrolling well and the board's sideways scroller itself, and scrolls each only as far as needed to show the whole card with `CARD_INTO_VIEW_MARGIN` of air. Smooth, or instant under reduced motion. Never `scrollIntoView`, which also scrolls the page and every ancestor. */
export const CARD_INTO_VIEW_MARGIN = 10
export function CardIntoView(cardEl: Element | null): boolean {
  if (!cardEl || !cardEl.closest) return false
  const well = cardEl.closest('[data-column-scroll]')
  const row = cardEl.closest('[data-board-scroll]')
  if (!well || !row) return false
  const still = typeof window !== 'undefined' && window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  const behavior: ScrollBehavior = still ? 'auto' : 'smooth'
  const m = CARD_INTO_VIEW_MARGIN
  const c = cardEl.getBoundingClientRect(), w = well.getBoundingClientRect(), r = row.getBoundingClientRect()
  /* the column's title floats over the well's top `head` px: a card is in view only below it */
  const top = w.top + BOARD_METRICS.head
  let dy = 0
  if (c.top < top + m) dy = c.top - top - m
  else if (c.bottom > w.bottom - m) dy = Math.min(c.top - top - m, c.bottom - w.bottom + m)
  if (dy) well.scrollTo({ top: well.scrollTop + dy, behavior })
  let dx = 0
  if (c.left < r.left + m) dx = c.left - r.left - m
  else if (c.right > r.right - m) dx = c.right - r.right + m
  if (dx) row.scrollTo({ left: row.scrollLeft + dx, behavior })
  return true
}

/** Each column's own bar, drawn by the frame on the column's right edge, in every engine: Firefox can make a browser bar only thin or normal, so it could never widen or show its arrows. `hit` 12 is the strip and each arrow's square; `rest` 4 and `near` 7 are its widths, the second with a wash and both arrows while the pointer is anywhere in the column; `inset` 2, `min` 32, `step` 40, `hold` 350 and `repeat` 40 are the sideways bar's. `foot` 12 is the strip the sideways bar floats over at the columns' foot, so the down arrow never lies under it. Only the picture is ours: the well still scrolls natively. */
export const COLUMN_BAR = { hit: 12, rest: 4, near: 7, inset: 2, min: 32, step: 40, hold: 350, repeat: 40, foot: 12 }
function ColumnBar({ well }: { well: RefObject<HTMLElement | null> }) {
  const track = useRef<HTMLDivElement | null>(null), thumb = useRef<HTMLDivElement | null>(null), up = useRef<HTMLDivElement | null>(null), down = useRef<HTMLDivElement | null>(null)
  useLayoutEffect(() => {
    const sc = well.current, tr = track.current, th = thumb.current, au = up.current, ad = down.current, col = tr && tr.parentElement
    if (!sc || !tr || !th || !au || !ad || !col) return
    const B = COLUMN_BAR
    let inside = false, drag: { y: number; top: number; k: number } | null = null, held: HTMLDivElement | null = null, lit: HTMLDivElement | null = null
    let rep: ReturnType<typeof setTimeout> | undefined, raf = 0, dirty = true, over = 0, len = 0, h = 0, painted = ''
    const queue = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; sync() }) }
    const remeasure = () => { dirty = true; queue() }
    const measure = () => {
      dirty = false
      over = sc.scrollHeight - sc.clientHeight
      if (over <= 1) { tr.style.display = 'none'; return }
      tr.style.display = 'block'
      len = tr.clientHeight - 2 * B.hit - 2 * B.inset
      h = Math.max(B.min, len * sc.clientHeight / sc.scrollHeight)
      th.style.height = h + 'px'
    }
    const sync = () => {
      if (dirty) measure()
      if (over <= 1) return
      th.style.transform = 'translateY(' + (B.hit + B.inset + (len - h) * Math.min(1, sc.scrollTop / over)) + 'px)'
      const big = inside || !!drag || !!held
      const press = big ? held || lit : null
      const key = (big ? 'b' : 'r') + (press === au ? 'u' : press === ad ? 'd' : '')
      if (key === painted) return
      painted = key
      th.style.width = (big ? B.near : B.rest) + 'px'
      tr.style.background = big ? 'var(--surface-hover)' : 'transparent'
      for (const el of [au, ad]) { el.style.opacity = big ? '1' : '0'; el.style.background = press === el ? 'var(--surface-press)' : 'transparent' }
    }
    const offs: Array<() => void> = []
    const on = (el: EventTarget, type: string, fn: EventListener, opt?: AddEventListenerOptions | boolean) => {
      el.addEventListener(type, fn, opt)
      offs.push(() => el.removeEventListener(type, fn, opt))
    }
    /* Layout is read only when it can change (a resize, cards added or removed): a scroll writes one transform, and the look is written only when it changes, never per pointer move. */
    on(col, 'pointerenter', () => { inside = true; queue() })
    on(col, 'pointerleave', () => { inside = false; lit = null; queue() })
    for (const el of [au, ad]) { on(el, 'pointerenter', () => { lit = el; queue() }); on(el, 'pointerleave', () => { if (lit === el) { lit = null; queue() } }) }
    on(sc, 'scroll', queue, { passive: true })
    /* The strip lies over the well: hand a wheel on it to the well, or it scrolls nothing. */
    on(tr, 'wheel', (e) => { const w = e as WheelEvent; if (!w.deltaY) return; w.preventDefault(); sc.scrollTop += wheelPx(w.deltaY, w.deltaMode, sc.clientHeight) }, { passive: false })
    /* A press on the bar is the bar's: it never selects, pans the column or counts as the background. */
    const mine = (e: Event) => e.stopPropagation()
    on(tr, 'mousedown', mine); on(tr, 'click', mine)
    const stopHold = () => { clearTimeout(rep); clearInterval(rep); rep = undefined; if (held) { held = null; queue() } }
    on(tr, 'pointerdown', (e) => {
      const p = e as PointerEvent
      if (p.button !== 0) return
      p.preventDefault(); p.stopPropagation()
      if (dirty) measure()
      const t = p.target as Node
      const arrow = au.contains(t) ? au : ad.contains(t) ? ad : null
      if (arrow) {
        const d = arrow === au ? -1 : 1
        held = arrow; arrow.setPointerCapture(p.pointerId)
        const nudge = () => { const was = sc.scrollTop; sc.scrollTop += d * B.step; if (sc.scrollTop === was) stopHold() }
        nudge()
        rep = setTimeout(() => { if (held) rep = setInterval(nudge, B.repeat) }, B.hold)
        queue(); return
      }
      /* Anywhere across the strip, level with the thumb, takes it; above or below it, nothing. */
      const b = th.getBoundingClientRect()
      if (p.clientY < b.top || p.clientY > b.bottom) return
      /* The drag's ratio is fixed at the press: no layout read per move. */
      drag = { y: p.clientY, top: sc.scrollTop, k: len > h ? over / (len - h) : 0 }
      tr.setPointerCapture(p.pointerId); queue()
    })
    on(tr, 'pointermove', (e) => { const p = e as PointerEvent; if (drag && drag.k) sc.scrollTop = drag.top + (p.clientY - drag.y) * drag.k })
    const drop = () => { if (drag) { drag = null; queue() } }
    for (const t of ['pointerup', 'pointercancel', 'lostpointercapture']) { on(tr, t, drop); on(au, t, stopHold); on(ad, t, stopHold) }
    /* A held arrow or a drag ends when the window loses focus, even with no pointerup. */
    on(window, 'blur', () => { stopHold(); drop() })
    const ro = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(remeasure)
    if (ro) { ro.observe(sc); ro.observe(col) }
    const mo = typeof MutationObserver === 'undefined' ? null : new MutationObserver(remeasure)
    if (mo) mo.observe(sc, { childList: true, subtree: true, characterData: true })
    sync()
    return () => { stopHold(); if (raf) cancelAnimationFrame(raf); for (const off of offs) off(); if (ro) ro.disconnect(); if (mo) mo.disconnect() }
  }, [well])
  const B = COLUMN_BAR, m = BOARD_METRICS
  const end: CSSProperties = { position: 'absolute', left: 0, width: B.hit, height: B.hit, opacity: 0, touchAction: 'none' }
  return (
    <div ref={track} aria-hidden="true" data-column-bar="" style={{ display: 'none', position: 'absolute', right: 0, top: m.head, bottom: B.foot, width: B.hit, zIndex: 1, touchAction: 'none' }}>
      <div ref={up} style={{ ...end, top: 0 }}><BarArrow dir={-1} vertical /></div>
      <div ref={thumb} style={{ position: 'absolute', top: 0, right: B.inset, width: B.rest, borderRadius: 999, background: 'var(--bark-300)', willChange: 'transform' }} />
      <div ref={down} style={{ ...end, bottom: 0 }}><BarArrow dir={1} vertical /></div>
    </div>
  )
}

/** One column: its own scrolling well, and its title floating over the well's top as frosted glass, so a card scrolling up passes visibly under the title instead of being cut on a line. No rule and no shadow. A short column stays short; a long one fills the board's height and scrolls inside itself. One that fills the height squares its bottom corners (`data-column-full`): a rounded foot read as the column's end. */
function Column({ c }: { c: BoardFrameColumn }) {
  const m = BOARD_METRICS
  const ref = useRef<HTMLElement>(null)
  const scroller = useRef<HTMLDivElement>(null)
  const [full, setFull] = useState(false)
  useLayoutEffect(() => {
    const el = ref.current, row = el && el.parentElement
    if (!el || !row || typeof ResizeObserver === 'undefined') return
    const check = () => { const f = el.offsetHeight >= row.clientHeight - BOARD_METRICS.bottom - 1; setFull((o) => (o === f ? o : f)) }
    const ro = new ResizeObserver(check)
    ro.observe(el); ro.observe(row); check()
    return () => ro.disconnect()
  }, [])
  const foot = full ? 0 : m.radius
  /* The bar's 12px strip is on the right, so half of it goes into each side's padding: 16 and 16, the strip inside the right one, the same in every engine now that the bar is drawn. The title row spans exactly the cards: the same 16 both sides, so the name starts on the cards' left edge and the count ends on their right. */
  const pl = m.well + COLUMN_BAR.hit / 2
  return (
    <section ref={ref} data-column-full={full ? '' : undefined} aria-label={typeof c.name === 'string' ? c.name : undefined} style={{ position: 'relative', width: m.column, flex: 'none', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', minHeight: 0, maxHeight: '100%', background: 'var(--surface-sunken)', borderRadius: m.radius + 'px ' + m.radius + 'px ' + foot + 'px ' + foot + 'px' }}>
      <div data-head="" data-sorted={c.sort && c.sort !== 'own' ? c.sort : undefined} style={{ position: 'absolute', top: 0, left: 0, right: 0, zIndex: 2, boxSizing: 'border-box', height: m.head, display: 'flex', alignItems: 'center', gap: 6, padding: '0 ' + pl + 'px', borderRadius: m.radius + 'px ' + m.radius + 'px 0 0', background: COLUMN_GLASS.fill, backdropFilter: COLUMN_GLASS.blur, WebkitBackdropFilter: COLUMN_GLASS.blur }}>
        <h3 style={{ margin: 0, fontSize: 13, fontWeight: 500, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', marginRight: 'auto' }}>{c.name}</h3>
        {c.onSort ? <ColumnSortButton sort={c.sort} onSort={c.onSort} column={typeof c.name === 'string' ? c.name : undefined} /> : null}
        <ColumnCount count={c.count} matches={c.matches} />
      </div>
      <div ref={scroller} data-column-scroll="" data-sb-none="" data-column={c.key ?? (typeof c.name === 'string' ? c.name : undefined)} style={{ flex: '0 1 auto', minHeight: 0, overflowY: 'auto', scrollPaddingTop: m.head + m.well, userSelect: 'text', WebkitUserSelect: 'text', display: 'flex', flexDirection: 'column', gap: 8, padding: (m.head + m.well) + 'px ' + pl + 'px ' + m.well + 'px ' + pl + 'px', borderRadius: m.radius + 'px ' + m.radius + 'px ' + foot + 'px ' + foot + 'px' }}>
        {c.children}
      </div>
      <ColumnBar well={scroller} />
    </section>
  )
}

/** Where Esc belongs to something else: a field being typed in (not a radio or checkbox, which have no use for Esc), and anything open. */
export const KEEPS_ESCAPE = 'select, textarea, [contenteditable], input:not([type="radio"]):not([type="checkbox"]), [role="dialog"], [role="menu"], [role="listbox"]'

/** What a click may land on without clearing the selection: anything that acts, any card, any open menu or list. Everything else in the frame (the wells' air, the gaps, the title row's empty stretch) is background. */
export const BOARD_INERT_SELECTOR = 'button, a, input, select, textarea, label, summary, [role="button"], [role="menu"], [role="menuitem"], [role="listbox"], [role="option"], [role="dialog"], [contenteditable], [data-grown], [data-board-card]'

/** A drag on the board's air scrolls it: a press where there is no card or control, then a drag, scrolls like grabbing paper. Up or down scrolls the column under the press; sideways scrolls the row of columns when it scrolls sideways, and a press in the gap between columns, or past the last one, drags the board sideways only. A drag picks ONE direction once it passes the slop and keeps it to the end, so a slightly crooked up-and-down drag never moves the board. It never starts a text selection there. A drag that starts INSIDE a card still selects its text. Mouse only. The slop is how far the pointer must move before it counts as a drag rather than a click: under it, the click still reaches `onBackgroundClick`; past it, the click that ends the drag does not. 4px chosen. */
export const DRAG_SCROLL_SLOP = 4

/** A card that changes column by itself travels there: a run starting, a pull request opening, a merge, or someone else's move read in on the next refresh. The card glides from where it was to where it is now, over `--dur-flight` on `--ease-settle`, and the cards it leaves and lands among slide up and down over the same time. A card the person DROPPED does not fly (`placedByHand`). Cards are found by the wrapper the host already draws round each one, `data-face` or `data-open`, holding the item id. */
export const CARD_MOVE = { dur: '--dur-flight', ease: '--ease-settle' }
function moveMs(root: Element) {
  const v = getComputedStyle(root).getPropertyValue(CARD_MOVE.dur).trim()
  const n = parseFloat(v)
  return isNaN(n) ? 400 : v.endsWith('ms') ? n : n * 1000
}
type MoveAnim = { cancel: () => void }
type MovableEl = HTMLElement & { _knMove?: MoveAnim | null }
function boardCards(root: HTMLElement) {
  const out = new Map<string, { el: MovableEl; col: string; well: HTMLElement }>()
  root.querySelectorAll<HTMLElement>('[data-column-scroll]').forEach((well, i) => {
    // A column is known by its key, not its place: adding or removing a column moves no card.
    const col = well.dataset.column || String(i)
    for (const el of Array.from(well.children) as MovableEl[]) {
      const id = el.dataset && (el.dataset.face || el.dataset.open)
      if (id) out.set(id, { el, col, well })
    }
  })
  return out
}
/* A crossing card is drawn as a GHOST on the frame while it travels: every well clips its content on both axes, so the real card could never be seen outside the well it lands in. The real card holds its new place, hidden, until the ghost arrives. */
function useCardMoves(root: RefObject<HTMLDivElement | null>, placedByHand?: { id: string; column?: string } | null) {
  const prev = useRef<Map<string, { col: string; x: number; y: number; box: DOMRect }> | null>(null)
  const hand = useRef<{ id: string; column?: string } | null>(null)
  const handSeen = useRef('')
  // Armed only when the value CHANGES, so a prop the host leaves set is spent after one landing.
  const handKey = placedByHand && placedByHand.id ? placedByHand.id + '|' + (placedByHand.column == null ? '' : placedByHand.column) : ''
  if (handKey !== handSeen.current) { handSeen.current = handKey; hand.current = handKey ? (placedByHand as { id: string; column?: string }) : null }
  useLayoutEffect(() => {
    const r = root.current
    if (!r || typeof window === 'undefined') return
    const now = boardCards(r)
    for (const { el } of now.values()) if (el._knMove) { el._knMove.cancel(); el._knMove = null }
    const at = new Map<string, { col: string; x: number; y: number; box: DOMRect }>()
    for (const [id, c] of now) { const b = c.el.getBoundingClientRect(), w = c.well.getBoundingClientRect(); at.set(id, { col: c.col, x: b.left - w.left, y: b.top - w.top + c.well.scrollTop, box: b }) }
    const before = prev.current
    prev.current = at
    if (!before) return
    const crossed: string[] = []
    for (const [id, a] of at) { const p = before.get(id); if (p && p.col !== a.col) crossed.push(id) }
    if (!crossed.length) return
    const ms = moveMs(r), ease = getComputedStyle(r).getPropertyValue(CARD_MOVE.ease).trim() || 'ease-out'
    const wells = new Map<string, HTMLElement>()
    r.querySelectorAll<HTMLElement>('[data-column-scroll]').forEach((w, i) => wells.set(w.dataset.column || String(i), w))
    const rr = r.getBoundingClientRect()
    for (const [id, a] of at) {
      const p = before.get(id)
      if (!p) continue
      const c = now.get(id)
      if (!c) continue
      if (p.col === a.col) {
        const dy = p.y - a.y
        if (!dy) continue
        const anim = c.el.animate([{ transform: 'translateY(' + dy + 'px)' }, { transform: 'translateY(0)' }], { duration: ms, easing: ease })
        c.el._knMove = anim
        anim.onfinish = () => { c.el._knMove = null }
        continue
      }
      const h = hand.current
      if (h && h.id === id && (h.column == null || c.well.dataset.column === String(h.column))) { hand.current = null; continue }
      const from = wells.get(p.col)
      if (!from) continue
      const fr = from.getBoundingClientRect()
      const dx = (fr.left + p.x) - a.box.left, dy = (fr.top + p.y - from.scrollTop) - a.box.top
      const ghost = c.el.cloneNode(true) as HTMLElement
      ghost.setAttribute('aria-hidden', 'true')
      ghost.removeAttribute('data-face'); ghost.removeAttribute('data-open')
      Object.assign(ghost.style, { position: 'absolute', left: (a.box.left - rr.left) + 'px', top: (a.box.top - rr.top) + 'px', width: a.box.width + 'px', margin: '0', zIndex: '5', pointerEvents: 'none' })
      r.appendChild(ghost)
      c.el.style.visibility = 'hidden'
      const anim = ghost.animate([{ transform: 'translate(' + dx + 'px, ' + dy + 'px)' }, { transform: 'translate(0, 0)' }], { duration: ms, easing: ease })
      const end = () => { ghost.remove(); c.el.style.visibility = ''; c.el._knMove = null }
      c.el._knMove = { cancel: () => { anim.cancel(); end() } }
      anim.onfinish = end
    }
  })
}

export interface BoardFrameColumn {
  /** stable key; defaults to `name` */
  key?: string
  name: ReactNode
  /** every card in the column */
  count: number
  /** while a filter is on: how many match. The count then reads "3 of 12". Omit with no filter */
  matches?: number
  /** the cards, or `EmptyColumn`, or placeholders */
  children?: ReactNode
  /** THIS COLUMN'S SORT: a sort value (`'created'`, `'created:asc'`), or `'own'` (GitHub's order, the default). The frame does NOT reorder `children`: sort them yourself with `SortColumnCards(cards, sort)`, the same order the keyboard's `CardFocusMove` columns use */
  sort?: string
  /** pass it and the column's title draws `ColumnSortButton` before the count; omit it and there is no button. Called with the NEW value, direction included: store it as given, per column, and remember it (`ColumnSortStore`) */
  onSort?: (sort: string) => void
}
export interface BoardFrameProps {
  /** the board's name, from GitHub. Omit it where the header's `ProjectMenu` already says it. */
  title?: ReactNode
  /** the line beside the title. Omit it where the header carries `ProjectMenu`: the read time goes in `RefreshButton`'s `updated`, the archive link in `DoneColumn`'s `archivedUrl`. */
  meta?: ReactNode
  /** the title row's right end, or with no title and no meta the filter row's far right end */
  tools?: ReactNode
  /** a line of its own under the title row, or with no title and no meta sharing its row with `tools` */
  filters?: ReactNode
  /** between the title row and the columns, not scrolling */
  notice?: ReactNode
  columns: BoardFrameColumn[]
  /** the element that scrolls sideways (the row of columns) */
  scrollRef?: RefObject<HTMLDivElement | null>
  /** a click on the board's BACKGROUND, or Esc: pass it to clear the selection. Cards, buttons, fields and menus never count as background */
  onBackgroundClick?: (e: ReactMouseEvent<HTMLDivElement> | KeyboardEvent) => void
  /** the card the person just dropped: `{ id, column }`. It lands without flying; it is spent when that card lands, and re-arms only when the value changes */
  placedByHand?: { id: string; column?: string } | null
  style?: Record<string, string | number>
}

/**
 * The board's frame: the title row, then the columns side by side. Each column scrolls on its own
 * under its own title. A short column stays short and keeps its cards in view; a long one fills the
 * board's height and runs to its bottom edge. The board itself scrolls only sideways, in a narrow window. The title row never
 * scrolls.
 *
 * The filters have a line of their own, under the title row and left-aligned, so a control that
 * appears or changes ("clear") moves nothing before it. The title row's right end holds only
 * `tools`: the `RefreshButton`, centred on the title's line.
 *
 * `columns` is the only way columns are drawn: each one's title and its well are one element, so
 * they cannot drift apart. Cards go in each column's `children`.
 */
export function BoardFrame({ title, meta, tools, filters, notice, columns = [], scrollRef, onBackgroundClick, placedByHand, style }: BoardFrameProps) {
  const m = BOARD_METRICS
  const frameEl = useRef<HTMLDivElement>(null)
  useCardMoves(frameEl, placedByHand)
  /* The row's element, for `SidewaysBar`; `scrollRef` still receives it. */
  const rowEl = useRef<HTMLDivElement | null>(null)
  const rowRef = useCallback((n: HTMLDivElement | null) => { rowEl.current = n; if (scrollRef) scrollRef.current = n }, [scrollRef])
  /* Esc clears it too, wherever focus is. Not when something else used the Esc first (the bell's
     list, a menu: they call preventDefault), and not while typing in a field. */
  const latest = useRef(onBackgroundClick)
  latest.current = onBackgroundClick
  const wantsKeys = !!onBackgroundClick
  useEffect(() => {
    if (!wantsKeys) return
    const key = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return
      const t = e.target as Element | null
      if (t && t.closest && t.closest(KEEPS_ESCAPE)) return
      latest.current?.(e)
    }
    // On WINDOW, so it runs after every document-level Esc handler has had its turn and called preventDefault.
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [wantsKeys])
  /* A click on the board's background clears the selection, but not after a drag and not on anything in BOARD_INERT_SELECTOR. */
  const panned = useRef(false)
  const onBg = onBackgroundClick ? (e: ReactMouseEvent<HTMLDivElement>) => {
    if (panned.current) { panned.current = false; return }
    if (e.button !== 0 || e.defaultPrevented) return
    const t = e.target as Element
    if (t.closest && t.closest(BOARD_INERT_SELECTOR)) return
    const sel = typeof window !== 'undefined' && window.getSelection && window.getSelection()
    if (sel && !sel.isCollapsed) return
    onBackgroundClick(e)
  } : undefined
  /* A press on something that cannot be selected clears the selection: the browser clears it only on a press in selectable text; on chrome, buttons and the board's air it leaves a stale highlight. */
  const onPress = (e: ReactMouseEvent<HTMLDivElement>) => {
    if (e.button !== 0 || e.shiftKey || typeof window === 'undefined' || !window.getSelection) return
    const s = window.getSelection()
    if (!s || s.isCollapsed) return
    const raw = e.target as Element | null
    const t = raw ? (raw.nodeType === 1 ? raw : raw.parentElement) : null
    if (t && getComputedStyle(t).userSelect !== 'none' && !t.closest('button, a, [role="button"]')) return
    s.removeAllRanges()
  }
  /* Drag the air to scroll: up or down scrolls the column under the press; sideways scrolls the row, when it scrolls. The direction is locked once the slop is passed. A press on a column's scrollbar, or outside the row, is left alone; the sideways bar stops its own presses. A press in a gap does nothing unless the row scrolls sideways. A press is prevented (so no selection starts), so the two things the browser would have done on it are done here: an old selection is cleared, and focus leaves whatever had it. */
  const panEnd = useRef<(() => void) | null>(null)
  useEffect(() => () => { if (panEnd.current) panEnd.current() }, [])
  const onPan = (e: ReactMouseEvent<HTMLDivElement>) => {
    if (e.button !== 0 || e.shiftKey || e.defaultPrevented) return
    const raw = e.target as Element | null
    const t = raw ? (raw.nodeType === 1 ? raw : raw.parentElement) : null
    if (!t || !t.closest || t.closest(BOARD_INERT_SELECTOR)) return
    const row = rowEl.current
    if (!row || !row.contains(t)) return
    const col = t.closest('[data-board-scroll] > section')
    const well = col ? col.querySelector<HTMLElement>('[data-column-scroll]') : null
    const canX = row.scrollWidth > row.clientWidth
    if (!well && !canX) return
    // A classic scrollbar sits past clientWidth (React's event has no offsetX, so measure).
    if (t === well) { const r = well.getBoundingClientRect(); if (e.clientX - r.left - well.clientLeft >= well.clientWidth) return }
    e.preventDefault()
    const sel = window.getSelection && window.getSelection()
    if (sel && !sel.isCollapsed) sel.removeAllRanges()
    const had = document.activeElement as HTMLElement | null
    if (had && had !== document.body && had.blur) had.blur()
    panned.current = false
    const canY = !!well && well.scrollHeight > well.clientHeight
    if (!canX && !canY) return
    const x0 = e.clientX, y0 = e.clientY, top0 = well ? well.scrollTop : 0, rowLeft0 = row.scrollLeft
    const frame = frameEl.current
    let axis: 'x' | 'y' | null = null, dx = 0, dy = 0, raf = 0
    // One scroll write per frame: a fast mouse sends moves faster than the screen draws.
    const paint = () => { raf = 0; if (axis === 'x') row.scrollLeft = rowLeft0 - dx; else if (well) well.scrollTop = top0 - dy }
    const move = (ev: MouseEvent) => {
      dx = ev.clientX - x0; dy = ev.clientY - y0
      if (!axis) {
        if (Math.max(Math.abs(dx), Math.abs(dy)) < DRAG_SCROLL_SLOP) return
        axis = Math.abs(dx) > Math.abs(dy) ? 'x' : 'y'
      }
      // A drag along a direction that cannot scroll moves nothing and is still a click, as before.
      if (axis === 'x' ? !canX : !canY) return
      if (!panned.current) { panned.current = true; if (frame) frame.style.cursor = 'grabbing' }
      if (!raf) raf = requestAnimationFrame(paint)
    }
    const end = () => {
      // The last move is never dropped: a pending frame is painted now.
      if (raf) { cancelAnimationFrame(raf); paint() }
      window.removeEventListener('mousemove', move)
      window.removeEventListener('mouseup', up)
      window.removeEventListener('blur', up)
      if (frame) frame.style.cursor = ''
      panEnd.current = null
    }
    // The click that ends a drag lands on whatever is under the pointer, maybe not the frame: let it reach onBg once, then forget the drag.
    const up = () => { end(); setTimeout(() => { panned.current = false }, 0) }
    window.addEventListener('mousemove', move)
    window.addEventListener('mouseup', up)
    window.addEventListener('blur', up)
    panEnd.current = end
  }
  return (
    <div ref={frameEl} onMouseDown={(e) => { onPress(e); onPan(e) }} onClick={onBg} data-board-frame="" style={{ position: 'relative', userSelect: 'none', WebkitUserSelect: 'none', height: '100%', minHeight: 0, minWidth: 0, display: 'flex', flexDirection: 'column', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...(style as CSSProperties) }}>
      {title || meta ? (
        <div data-board-title="" style={{ flex: 'none', position: 'relative', zIndex: 4, display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 14, rowGap: 10, padding: m.titleTop + 'px ' + m.pad + 'px ' + m.titleBottom + 'px' }}>
          <div style={{ display: 'flex', alignItems: 'baseline', flexWrap: 'wrap', columnGap: 14, rowGap: 2, minWidth: 0, marginRight: 'auto' }}>
            {title ? <h2 style={{ margin: 0, fontSize: 18, lineHeight: 1.3, fontWeight: 600, overflowWrap: 'anywhere', userSelect: 'text', WebkitUserSelect: 'text' }}>{title}</h2> : null}
            {meta ? <span style={{ fontSize: 13, color: 'var(--text-2)', userSelect: 'text', WebkitUserSelect: 'text' }}>{meta}</span> : null}
          </div>
          {tools ? <div style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 6 }}>{tools}</div> : null}
        </div>
      ) : null}
      {!(title || meta) && (filters || tools) ? (
        // One row: with no title or meta, the filters on the left and the tools at the far right, giving the columns their height back.
        <div data-board-filters="" style={{ flex: 'none', position: 'relative', zIndex: 4, display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 24, rowGap: 10, padding: m.titleTop + 'px ' + m.pad + 'px ' + m.titleBottom + 'px' }}>
          {filters ? <div style={{ flex: '1 1 auto', minWidth: 0 }}>{filters}</div> : null}
          {tools ? <div style={{ flex: 'none', marginLeft: 'auto', display: 'flex', alignItems: 'center', gap: 6 }}>{tools}</div> : null}
        </div>
      ) : null}
      {filters && (title || meta) ? <div data-board-filters="" style={{ flex: 'none', position: 'relative', zIndex: 4, padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{filters}</div> : null}
      {notice ? <div style={{ flex: 'none', userSelect: 'text', WebkitUserSelect: 'text', padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{notice}</div> : null}
      <div ref={rowRef} data-board-scroll="" data-sb-none="" style={{ flex: 1, minHeight: 0, overflowX: 'auto', overflowY: 'hidden', display: 'flex', alignItems: 'flex-start', gap: m.gap, padding: '0 ' + m.pad + 'px ' + m.bottom + 'px' }}>
        {columns.map((c) => <Column key={c.key == null ? (typeof c.name === 'string' ? c.name : undefined) : c.key} c={c} />)}
      </div>
      <SidewaysBar row={rowEl} />
    </div>
  )
}
