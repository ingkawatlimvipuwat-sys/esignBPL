import { describe, expect, it } from 'vitest'
import { DEFAULT_H, DEFAULT_W, MIN_H, MIN_W, PRESETS, centredAt, fit, preset } from './field'

describe('signature spot geometry', () => {
  it('keeps a box inside the page and above the minimum size', () => {
    expect(fit({ page: 1, x: 0.9, y: 0.98, w: 0.3, h: 0.07 })).toEqual({ page: 1, x: 0.7, y: 0.93, w: 0.3, h: 0.07 })
    expect(fit({ page: 2, x: -1, y: -1, w: 0.001, h: 0.001 })).toEqual({ page: 2, x: 0, y: 0, w: MIN_W, h: MIN_H })
    expect(fit({ page: 1, x: 0, y: 0, w: 5, h: 5 })).toEqual({ page: 1, x: 0, y: 0, w: 1, h: 1 })
  })

  it('a tap gives the same spot on a phone and on a desktop', () => {
    // The page is 300px wide on a phone and 900px on a desktop; the tap is at the same place on the paper.
    const phone = centredAt(1, 150 / 300, 200 / 424), desktop = centredAt(1, 450 / 900, 600 / 1272)
    expect(phone.x).toBeCloseTo(desktop.x, 3); expect(phone.y).toBeCloseTo(desktop.y, 3)
    expect(phone).toMatchObject({ page: 1, w: DEFAULT_W, h: DEFAULT_H })
    expect(phone.x).toBeCloseTo(0.5 - DEFAULT_W / 2)
  })

  it('every keyboard preset lies inside the page', () => {
    for (const p of PRESETS) {
      const b = preset(3, p)
      expect(b.page).toBe(3)
      expect(b.x).toBeGreaterThanOrEqual(0); expect(b.y).toBeGreaterThanOrEqual(0)
      expect(b.x + b.w).toBeLessThanOrEqual(1); expect(b.y + b.h).toBeLessThanOrEqual(1)
    }
    expect(preset(1, 'bottomRight').x).toBeGreaterThan(preset(1, 'bottomLeft').x)
    expect(preset(1, 'bottomLeft').y).toBeGreaterThan(preset(1, 'topLeft').y)
  })
})
