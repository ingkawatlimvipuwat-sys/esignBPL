import type { FieldBox } from '../api/types'

// Signature spot geometry: fractions of the visible page, origin top-left (same numbers on phone and desktop).
export const DEFAULT_W = 0.3, DEFAULT_H = 0.07, MIN_W = 0.05, MIN_H = 0.02

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v))
const round = (v: number) => Math.round(v * 100000) / 100000

/** Keeps a box inside the page and above the minimum size. */
export function fit(b: FieldBox): FieldBox {
  const w = clamp(b.w, MIN_W, 1), h = clamp(b.h, MIN_H, 1)
  return { page: b.page, x: round(clamp(b.x, 0, 1 - w)), y: round(clamp(b.y, 0, 1 - h)), w: round(w), h: round(h) }
}

/** A default-sized box centred on a tap. */
export const centredAt = (page: number, x: number, y: number, w = DEFAULT_W, h = DEFAULT_H): FieldBox => fit({ page, x: x - w / 2, y: y - h / 2, w, h })

export const PRESETS = ['bottomLeft', 'bottomCentre', 'bottomRight', 'middleLeft', 'middleCentre', 'middleRight', 'topLeft', 'topCentre', 'topRight'] as const
export type Preset = (typeof PRESETS)[number]

/** Keyboard alternative to tapping: nine fixed places on a page. */
export function preset(page: number, p: Preset, w = DEFAULT_W, h = DEFAULT_H): FieldBox {
  const x = p.endsWith('Left') ? 0.08 : p.endsWith('Right') ? 0.92 - w : (1 - w) / 2
  const y = p.startsWith('top') ? 0.08 : p.startsWith('bottom') ? 0.9 - h : (1 - h) / 2
  return fit({ page, x, y, w, h })
}
