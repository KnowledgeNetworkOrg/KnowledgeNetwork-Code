# Knowledge Network Code — dark Tailwind classes → the design system's light palette

Written 2026-10-03 for tasks KC-002 to KC-005. It is read inside the app's repo as
`design-system/guidelines/kn-code-light-map.md`. Every class on the right is defined by
`src/frontend/src/ds/tailwind/kn-theme.css`, which the app has loaded since KC-001.

**How to use it:** replace each stock-palette class with the one this table gives for the same ROLE.
The role matters more than the shade. For example, `bg-gray-800` on a column is a well (`bg-sunken`),
but on a button it is a control (see Buttons). Don't change layout, spacing, radii, icons, copy or
behaviour. Only colours change.

**Opacity suffixes** (`/60`, `/50`, `/30`) on the dark classes are dropped. The light palette has
its own washes, so don't carry the suffix over unless the row says so.

## Surfaces

- page background `bg-gray-900` (App) → `bg-canopy`
- top bar `bg-gray-950` → `bg-paper`
- board / run column `bg-gray-800/60` → `bg-sunken`
- card `bg-gray-900` → `bg-raised`
- settings section `bg-gray-800/40` → `bg-paper`
- inset well (transcript list, `pre`, textarea) `bg-gray-950/60` → `bg-sunken`
- text input / select `bg-gray-900` → `bg-raised`

## Borders

- divisions inside a card or column (`border-gray-800`, `border-b border-gray-700`) → `border-hair`
- card and section edges (`border-gray-700`, `border-gray-800` on a section) → `border-rule`
- card hover `hover:border-gray-600` → `hover:border-frame`
- input focus `focus:border-blue-500` → `focus:border-primary` (moss: the field you are in is where you act, the same green as Save; owner, 2026-10-03, option A on `ideas/input-focus-rig.html` — this line said `focus:border-selected` until then); `focus:border-amber-600` → `focus:border-walk`
- run column's top accent `border-t-gray-500/70` → `border-t-frame`

## Text

- titles and primary text `text-gray-100`, `text-gray-200`, `text-white` → `text-ink-1`
- body and readable secondary `text-gray-300`, `text-gray-400` → `text-ink-2`
- quiet text (meta, "Nothing here", hints, disabled) `text-gray-500`, `text-gray-600`, `text-gray-700` → `text-ink-3`
- placeholder `placeholder:text-gray-600` → `placeholder:text-ink-3`
- any `hover:text-gray-200` / `hover:text-gray-300` / `hover:text-white` → `hover:text-ink-1`

## Meaning colours

Each meaning keeps ONE family:

- **brand / success / merge** (was emerald, and the blue logo icon): fill `bg-primary`, hover
  `hover:bg-primary-ink`, text on it `text-ink-inverse`; success text and links
  `text-ink-accent` (`hover:text-primary`); success icon `text-primary`; chip
  `bg-primary-wash text-primary-ink`
- **in progress / working / running / info** (was blue, except the logo): icon `text-selected`;
  chip and info box `bg-selected-wash text-ink-1`; info box border `border-selected/30`; link
  hover `hover:text-selected`
- **waiting on a person / fix requested / priority / caution** (was amber): icon `text-walk`;
  chip `bg-walk-wash text-ink-walk`; notice box `border-border-walk bg-walk-wash`, its text
  `text-ink-walk`; filled button `bg-walk text-ink-inverse hover:bg-ink-walk`
- **error / failed / refused** (was red): icon `text-danger`; notice box
  `border-danger/40 bg-danger-wash`, its title `text-danger`, its detail `text-ink-2`; inline
  error line `text-danger`; chip `bg-danger-wash text-danger`; destructive button
  `bg-danger-wash text-danger border border-danger/40 hover:bg-danger hover:text-ink-inverse`;
  `hover:text-red-400` → `hover:text-danger`
- **size chip** (was indigo): `bg-selected-wash text-ink-2`
- **neutral chip / count** (was `bg-gray-700 text-gray-300`): `bg-sunken-2 text-ink-2`;
  cancelled and interrupted status chips → `bg-sunken text-ink-2`
- **nav badge** (was `bg-blue-900/60 text-blue-200`): `bg-selected-wash text-ink-1`

## Buttons

- neutral filled (`bg-gray-800`, `bg-gray-700` + `hover:bg-gray-700`/`600`) →
  `bg-raised border border-rule text-ink-1 hover:bg-hover-raised`
- ghost (transparent + `hover:bg-gray-800 hover:text-white`) → `hover:bg-hover hover:text-ink-1`
- primary (Settings save, `bg-blue-600 hover:bg-blue-500 text-white`) →
  `bg-primary hover:bg-primary-ink text-ink-inverse`
- disabled fills (`disabled:bg-gray-700`, `disabled:bg-gray-800`) → `disabled:bg-sunken`;
  disabled text (`disabled:text-gray-400/600/700`) → `disabled:text-ink-3`; keep `disabled:opacity-*`
- nav item active `bg-gray-800 text-gray-100` → `bg-press text-ink-1`; inactive →
  `text-ink-3 hover:bg-hover hover:text-ink-1`

## Step and status marks (Runs page)

Step bar fills:

- Waiting → `bg-sunken-2`
- Running → `bg-selected animate-pulse`
- Succeeded → `bg-primary`
- FixRequested → `bg-walk`
- Failed → `bg-danger`
- Interrupted → `bg-ink-3`
- Skipped → `bg-sunken`
- Cancelled → `bg-frame`

Step icons follow the meaning colours: running `text-selected`, done `text-primary`, fix
`text-walk`, failed `text-danger`, everything quiet `text-ink-3`.

## Check

When a file is finished, this must print nothing:

    rg -n "(bg|text|border|ring|divide|placeholder|from|to)-(gray|slate|zinc|neutral|blue|sky|indigo|red|amber|yellow|orange|green|emerald|purple)-[0-9]" <file>
