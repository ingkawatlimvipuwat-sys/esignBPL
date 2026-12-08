import { fireEvent, render, screen } from '@testing-library/react'
import { beforeAll, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { Strokes } from '../api/types'
import { SignaturePad, SignaturePreview } from './SignaturePad'

/** jsdom has no layout: give the pad a size. */
function sized(el: Element, width: number, height: number) {
  el.getBoundingClientRect = () => ({ left: 0, top: 0, width, height, right: width, bottom: height, x: 0, y: 0, toJSON: () => ({}) })
}
function draw(pad: Element, width: number, height: number, points = 12) {
  fireEvent.pointerDown(pad, { pointerId: 1, pointerType: 'touch', clientX: width * 0.1, clientY: height * 0.5 })
  for (let i = 1; i <= points; i++) fireEvent.pointerMove(pad, { pointerId: 1, clientX: width * (0.1 + 0.06 * i), clientY: height * (0.5 + (i % 2 ? 0.2 : -0.2)) })
  fireEvent.pointerUp(pad, { pointerId: 1 })
}

describe('SignaturePad', () => {
  beforeAll(async () => { await i18n.changeLanguage('en') })
  it('reports strokes as fractions of the pad, and nothing while empty', () => {
    const onChange = vi.fn<(s: Strokes | null) => void>()
    render(<SignaturePad label="Signature pad" onChange={onChange} />)
    const pad = screen.getByRole('img', { name: 'Signature pad' })
    sized(pad, 300, 100)
    expect(screen.getByRole('button', { name: /clear/i })).toBeDisabled()
    draw(pad, 300, 100)
    const s = onChange.mock.calls.at(-1)![0]!
    expect(s.aspect).toBe(3)
    expect(s.strokes).toHaveLength(1)
    expect(s.strokes[0][0]).toEqual([0.1, 0.5])
    expect(s.strokes[0].flat().every((v) => v >= 0 && v <= 1)).toBe(true)
  })

  it('a tap alone is not a signature, and Clear empties the pad', () => {
    const onChange = vi.fn<(s: Strokes | null) => void>()
    render(<SignaturePad label="Signature pad" onChange={onChange} />)
    const pad = screen.getByRole('img', { name: 'Signature pad' })
    sized(pad, 300, 100)
    fireEvent.pointerDown(pad, { pointerId: 1, clientX: 150, clientY: 50 }); fireEvent.pointerUp(pad, { pointerId: 1 })
    expect(onChange).toHaveBeenLastCalledWith(null)
    draw(pad, 300, 100)
    expect(onChange.mock.calls.at(-1)![0]).not.toBeNull()
    fireEvent.click(screen.getByRole('button', { name: /clear/i }))
    expect(onChange).toHaveBeenLastCalledWith(null)
  })

  it('a stroke continued after the device is rotated stays in proportion', () => {
    const onChange = vi.fn<(s: Strokes | null) => void>()
    render(<SignaturePad label="Signature pad" onChange={onChange} />)
    const pad = screen.getByRole('img', { name: 'Signature pad' })
    sized(pad, 300, 100)
    draw(pad, 300, 100)
    sized(pad, 600, 200)                                           // rotated mid-signature: the pad is now twice as large
    fireEvent.pointerDown(pad, { pointerId: 2, clientX: 300, clientY: 100 })
    fireEvent.pointerMove(pad, { pointerId: 2, clientX: 360, clientY: 100 }); fireEvent.pointerUp(pad, { pointerId: 2 })
    const s = onChange.mock.calls.at(-1)![0]!
    expect(s.strokes[0][0]).toEqual([0.1, 0.5])                    // the earlier stroke did not move
    expect(s.strokes[1]).toEqual([[0.5, 0.5], [0.6, 0.5]])         // the new one is measured against the new size
  })

  it('a second finger does not start a second stroke', () => {
    const onChange = vi.fn<(s: Strokes | null) => void>()
    render(<SignaturePad label="Signature pad" onChange={onChange} />)
    const pad = screen.getByRole('img', { name: 'Signature pad' })
    sized(pad, 300, 100)
    fireEvent.pointerDown(pad, { pointerId: 1, clientX: 30, clientY: 50 })
    fireEvent.pointerDown(pad, { pointerId: 2, clientX: 200, clientY: 50 })
    for (let i = 1; i <= 10; i++) fireEvent.pointerMove(pad, { pointerId: 1, clientX: 30 + 20 * i, clientY: 50 + (i % 2) * 20 })
    fireEvent.pointerUp(pad, { pointerId: 1 })
    expect(onChange.mock.calls.at(-1)![0]!.strokes).toHaveLength(1)
  })

  it('preview draws vector ink with an accessible name', () => {
    render(<SignaturePreview label="Your signature" strokes={{ aspect: 3, strokes: [[[0.1, 0.5], [0.9, 0.5]]] }} />)
    expect(screen.getByRole('img', { name: 'Your signature' }).querySelector('path')!.getAttribute('d')).toMatch(/^M/)
  })
})
