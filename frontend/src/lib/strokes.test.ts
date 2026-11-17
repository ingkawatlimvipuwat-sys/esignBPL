import { describe, expect, it } from 'vitest'
import { MAX_POINTS, MAX_STROKES, hasInk, normalise, pointCount, svgPath, toStrokes, withinLimits, type Point } from './strokes'

const line = (n: number, y = 0.5): Point[] => Array.from({ length: n }, (_, i) => [0.1 + (0.8 * i) / Math.max(1, n - 1), y] as Point)

describe('signature strokes', () => {
  it('stores a pointer position as a fraction of the pad, whatever the pad size', () => {
    const phone = { left: 10, top: 100, width: 300, height: 100 }, rotated = { left: 40, top: 20, width: 600, height: 200 }
    expect(normalise(160, 150, phone)).toEqual([0.5, 0.5])
    expect(normalise(340, 120, rotated)).toEqual([0.5, 0.5])        // same place after the screen was rotated
    expect(normalise(-50, 9999, phone)).toEqual([0, 1])             // never outside the pad
  })

  it('needs real ink: not empty, not a dot', () => {
    expect(hasInk([])).toBe(false)
    expect(hasInk([line(3)])).toBe(false)
    expect(hasInk([Array.from({ length: 30 }, () => [0.5, 0.5] as Point)])).toBe(false)
    expect(hasInk([line(20)])).toBe(true)
  })

  it('stays inside the server limits and keeps the ends of each stroke', () => {
    const big = withinLimits([line(MAX_POINTS + 2000), line(10)])
    expect(pointCount(big)).toBeLessThanOrEqual(MAX_POINTS)
    expect(big[0][0]).toEqual([0.1, 0.5]); expect(big[0].at(-1)![0]).toBeCloseTo(0.9)
    expect(big[1]).toHaveLength(10)
    expect(withinLimits(Array.from({ length: 80 }, () => line(4)))).toHaveLength(MAX_STROKES)
    expect(toStrokes([line(10)], 99).aspect).toBe(8)
  })

  it('draws the ink cropped and centred as an SVG path', () => {
    const d = svgPath({ aspect: 3, strokes: [[[0.2, 0.4], [0.8, 0.6]], [[0.5, 0.5]]] }, 300, 100, 0)
    expect(d.startsWith('M0.0 ')).toBe(true)                        // cropped: starts at the left edge
    expect(d).toContain('L300.0 ')
    expect(d.match(/M/g)).toHaveLength(2)
    expect(svgPath({ aspect: 3, strokes: [] }, 300, 100)).toBe('')
  })
})
