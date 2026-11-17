import { useCallback, useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Eraser } from 'lucide-react'
import type { Strokes } from '../api/types'
import { hasInk, normalise, svgPath, toStrokes, type Point } from '../lib/strokes'

/** A drawn signature shown as vector ink (never an image). */
export function SignaturePreview({ strokes, label, width = 300, height = 100 }: { strokes: Strokes; label: string; width?: number; height?: number }) {
  return (
    <svg className="sig-preview" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={label}>
      <path d={svgPath(strokes, width, height)} />
    </svg>
  )
}

/**
 * Signature pad for finger, pen or mouse (UI spec §6). Points are kept as fractions of the pad, so a resize or a
 * rotation of the device redraws the same signature instead of distorting it. No CSS rotation is used.
 */
export function SignaturePad({ onChange, label }: { onChange: (s: Strokes | null) => void; label: string }) {
  const { t } = useTranslation()
  const canvas = useRef<HTMLCanvasElement>(null)
  const strokes = useRef<Point[][]>([])
  const drawing = useRef<number | null>(null)
  const [empty, setEmpty] = useState(true)

  const redraw = useCallback(() => {
    const c = canvas.current
    if (!c) return
    const rect = c.getBoundingClientRect()
    const dpr = window.devicePixelRatio || 1
    if (c.width !== Math.round(rect.width * dpr) || c.height !== Math.round(rect.height * dpr)) { c.width = Math.round(rect.width * dpr); c.height = Math.round(rect.height * dpr) }
    const g = c.getContext('2d')
    if (!g) return
    g.setTransform(dpr, 0, 0, dpr, 0, 0)
    g.clearRect(0, 0, rect.width, rect.height)
    g.lineWidth = 2.2; g.lineCap = 'round'; g.lineJoin = 'round'; g.strokeStyle = '#0d1a66'
    for (const s of strokes.current) {
      g.beginPath()
      s.forEach(([x, y], i) => (i === 0 ? g.moveTo(x * rect.width, y * rect.height) : g.lineTo(x * rect.width, y * rect.height)))
      if (s.length === 1) g.lineTo(s[0][0] * rect.width + 0.1, s[0][1] * rect.height)
      g.stroke()
    }
  }, [])

  const report = useCallback(() => {
    const c = canvas.current
    const rect = c?.getBoundingClientRect()
    const ok = hasInk(strokes.current)
    setEmpty(strokes.current.length === 0)
    onChange(ok && rect ? toStrokes(strokes.current, rect.width / (rect.height || 1)) : null)
  }, [onChange])

  useEffect(() => {
    redraw()
    const c = canvas.current
    if (!c || typeof ResizeObserver === 'undefined') return
    const ro = new ResizeObserver(() => redraw())   // orientation change or window resize
    ro.observe(c)
    return () => ro.disconnect()
  }, [redraw])

  function point(e: React.PointerEvent<HTMLCanvasElement>): Point {
    return normalise(e.clientX, e.clientY, e.currentTarget.getBoundingClientRect())
  }
  function down(e: React.PointerEvent<HTMLCanvasElement>) {
    if (drawing.current !== null || (e.pointerType === 'mouse' && e.button !== 0)) return
    e.preventDefault()
    drawing.current = e.pointerId
    e.currentTarget.setPointerCapture?.(e.pointerId)
    strokes.current.push([point(e)])
    redraw()
  }
  function move(e: React.PointerEvent<HTMLCanvasElement>) {
    if (drawing.current !== e.pointerId) return
    e.preventDefault()
    const s = strokes.current[strokes.current.length - 1]
    const p = point(e), last = s[s.length - 1]
    if (p[0] === last[0] && p[1] === last[1]) return
    s.push(p)
    redraw()
  }
  function up(e: React.PointerEvent<HTMLCanvasElement>) {
    if (drawing.current !== e.pointerId) return
    drawing.current = null
    report()
  }
  function clear() { strokes.current = []; drawing.current = null; redraw(); report() }

  return (
    <div className="sig-pad">
      <canvas ref={canvas} className="sig-canvas" role="img" aria-label={label}
        onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up} />
      <div className="sig-pad-foot">
        <span className="muted">{t('sign.padHint')}</span>
        <button type="button" className="btn btn-secondary" onClick={clear} disabled={empty}><Eraser aria-hidden="true" size={16} />{t('sign.clear')}</button>
      </div>
    </div>
  )
}
