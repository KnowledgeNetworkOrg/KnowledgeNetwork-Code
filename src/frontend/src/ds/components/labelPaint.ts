/** GitHub's own `{ name, color }` (`color` the six-digit hex, with or without '#'), or a bare name. */
export type IssueLabel = string | { name: string; color?: string | null }

/** Matches `--hue-<name>` in tokens/colors.css. */
const HUE_RING = ['rose', 'brick', 'clay', 'amber', 'honey', 'olive', 'lime', 'leaf', 'fern', 'jade', 'teal', 'river', 'cobalt', 'iris', 'violet', 'mallow']

/** A second copy of the ring's angles, because no CSS custom property can be compared at runtime.
 *  A hue added to the ring or to tokens/colors.css must add its degree here too. */
const HUE_DEGREES: Record<string, number> = { rose: 350, brick: 20, clay: 42, amber: 65, honey: 88, olive: 110, lime: 130, leaf: 148, fern: 166, jade: 183, teal: 198, river: 214, cobalt: 236, iris: 262, violet: 292, mallow: 322 }

export function LabelName(label: IssueLabel | null | undefined): string {
  return label == null ? '' : typeof label === 'string' ? label : String(label.name || '')
}

function hexHueChroma(hex: unknown): { h: number; c: number } | null {
  const m = /^#?([0-9a-f]{6})$/i.exec(String(hex || '').trim())
  if (!m) return null
  const n = parseInt(m[1], 16)
  const lin = (v: number) => { v /= 255; return v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4) }
  const r = lin((n >> 16) & 255), g = lin((n >> 8) & 255), b = lin(n & 255)
  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
  const mm = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
  const A = 1.9779984951 * l - 2.4285922050 * mm + 0.4505937099 * s
  const B = 0.0259040371 * l + 0.7827717662 * mm - 0.8086757660 * s
  return { h: (Math.atan2(B, A) * 180 / Math.PI + 360) % 360, c: Math.hypot(A, B) }
}

/** Chosen: GitHub's own greys (`ededed`, `cfd3d7`) measure under 0.01 OKLab chroma, its palest tints
 *  (`d4c5f9`, `c5def5`) over 0.04. A grey is a choice the repo owner made, not a colour to invent. */
export const LABEL_GREY_CHROMA = 0.03

/** Snapped to the ring so a red `bug` stays red inside this palette. With no colour, a hash of the name,
 *  so one name is one hue on every board and visit with nothing stored. Two close colours, or two
 *  hashed names, can share a hue; that is accepted. */
function labelHue(label: IssueLabel): string | null {
  const color = label && typeof label === 'object' ? label.color : null
  if (color) {
    const hc = hexHueChroma(color)
    if (hc) {
      if (hc.c < LABEL_GREY_CHROMA) return null
      let best: string | null = null, bestD = 999
      for (const name of HUE_RING) { const d = Math.abs(((hc.h - HUE_DEGREES[name]) % 360 + 540) % 360 - 180); if (d < bestD) { bestD = d; best = name } }
      return best
    }
  }
  const name = LabelName(label).trim().toLowerCase()
  if (!name) return null
  let h = 2166136261
  for (let i = 0; i < name.length; i++) { h ^= name.charCodeAt(i); h = Math.imul(h, 16777619) }
  return HUE_RING[(h >>> 0) % 16]
}

export interface LabelPaintValue { hue: string | null; wash: string; ink: string }

const LABEL_PAINT_CACHE = new Map<string, LabelPaintValue>()

export function LabelPaint(label: IssueLabel): LabelPaintValue {
  // The same few labels repeat on every card and render; bounded so a long session cannot grow it without limit.
  const key = LabelName(label) + '\u0000' + (label && typeof label === 'object' && label.color ? String(label.color).toLowerCase() : '')
  const hit = LABEL_PAINT_CACHE.get(key)
  if (hit) return hit
  const hue = labelHue(label)
  const out = Object.freeze(hue ? { hue, wash: `var(--hue-${hue}-wash-raised)`, ink: `var(--hue-${hue}-ink)` } : { hue: null, wash: 'var(--surface-sunken-2)', ink: 'var(--text-2)' })
  if (LABEL_PAINT_CACHE.size >= 512) LABEL_PAINT_CACHE.clear()
  LABEL_PAINT_CACHE.set(key, out)
  return out
}
