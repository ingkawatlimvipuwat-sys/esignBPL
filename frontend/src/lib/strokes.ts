import type { Strokes } from '../api/types'

// Signature strokes as numbers (UI spec §6): points are fractions of the pad, so they survive resizing and rotation of
// the screen, and the server can draw them without accepting an image. Limits mirror the server's StrokeRules.
export const MAX_STROKES = 50, MAX_POINTS = 5000, MIN_POINTS = 8, MIN_EXTENT = 0.05

export type Point = [number, number]

const clamp01 = (v: number) => Math.min(1, Math.max(0, v))
const round4 = (v: number) => Math.round(v * 10000) / 10000

/** A pointer position relative to the pad's box, as fractions of the pad. */
export function normalise(clientX: number, clientY: number, rect: { left: number; top: number; width: number; height: number }): Point {
  return [round4(clamp01((clientX - rect.left) / (rect.width || 1))), round4(clamp01((clientY - rect.top) / (rect.height || 1)))]
}

export const pointCount = (strokes: Point[][]) => strokes.reduce((n, s) => n + s.length, 0)

/** Enough ink to be a signature: not empty, not a single dot. */
export function hasInk(strokes: Point[][]): boolean {
  const pts = strokes.flat()
  if (pts.length < MIN_POINTS) return false
  const xs = pts.map((p) => p[0]), ys = pts.map((p) => p[1])
  return Math.max(...xs) - Math.min(...xs) >= MIN_EXTENT || Math.max(...ys) - Math.min(...ys) >= MIN_EXTENT
}

/** Keeps within the server's limits by dropping every other point of the longest strokes (shape is kept). */
export function withinLimits(strokes: Point[][]): Point[][] {
  let out = strokes.filter((s) => s.length > 0).slice(0, MAX_STROKES)
  while (pointCount(out) > MAX_POINTS) {
    const longest = Math.max(...out.map((s) => s.length))
    out = out.map((s) => (s.length === longest && s.length > 2 ? s.filter((_, i) => i % 2 === 0 || i === s.length - 1) : s))
    if (longest <= 2) break
  }
  return out
}

export function toStrokes(strokes: Point[][], aspect: number): Strokes {
  return { aspect: round4(Math.min(8, Math.max(0.5, aspect))), strokes: withinLimits(strokes) }
}

/** SVG path data for a box of `width` x `height`, the ink cropped to its bounds and centred with its proportions kept. */
export function svgPath(s: Strokes, width: number, height: number, pad = 4): string {
  const pts = s.strokes.flat()
  if (pts.length === 0) return ''
  const minX = Math.min(...pts.map((p) => p[0])), maxX = Math.max(...pts.map((p) => p[0]))
  const minY = Math.min(...pts.map((p) => p[1])), maxY = Math.max(...pts.map((p) => p[1]))
  const inkW = Math.max((maxX - minX) * s.aspect, 1e-6), inkH = Math.max(maxY - minY, 1e-6)
  const scale = Math.min((width - 2 * pad) / inkW, (height - 2 * pad) / inkH)
  const ox = (width - inkW * scale) / 2, oy = (height - inkH * scale) / 2
  const at = (p: Point) => `${(ox + (p[0] - minX) * s.aspect * scale).toFixed(1)} ${(oy + (p[1] - minY) * scale).toFixed(1)}`
  return s.strokes.map((st) => (st.length === 1 ? `M${at(st[0])}L${at(st[0])}` : `M${st.map(at).join('L')}`)).join('')
}
