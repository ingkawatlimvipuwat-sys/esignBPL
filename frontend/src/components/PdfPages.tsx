import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { GlobalWorkerOptions, getDocument, type PDFDocumentProxy } from 'pdfjs-dist'
import workerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url'

// pdf.js (Apache-2.0, pinned) served from our own origin; the worker is a same-origin file, so the page's CSP
// (default-src 'self') covers it. Canvas rendering only: no text layer, no annotation layer, no form or script support.
GlobalWorkerOptions.workerSrc = workerUrl

export interface PageInfo { number: number; width: number; height: number }

function PageCanvas({ doc, number, width, onSize }: { doc: PDFDocumentProxy; number: number; width: number; onSize: (p: PageInfo) => void }) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    let cancelled = false
    let task: { cancel: () => void; promise: Promise<unknown> } | null = null
    void (async () => {
      const page = await doc.getPage(number)
      if (cancelled || !ref.current) return
      const base = page.getViewport({ scale: 1 })               // honours /Rotate and the crop box: the page as displayed
      const dpr = Math.min(window.devicePixelRatio || 1, 2)
      const viewport = page.getViewport({ scale: (width / base.width) * dpr })
      const canvas = ref.current
      canvas.width = Math.round(viewport.width); canvas.height = Math.round(viewport.height)
      onSize({ number, width: base.width, height: base.height })
      task = page.render({ canvas, viewport })
      try { await task.promise } catch { /* cancelled by a re-render */ }
    })()
    return () => { cancelled = true; task?.cancel() }
  }, [doc, number, width, onSize])
  return <canvas ref={ref} className="pdf-canvas" />
}

/**
 * Shows every page of a PDF, one under another, at the width of its container. `overlay(page)` is drawn on top of each
 * page in a box of exactly the page's size, so children can position themselves in percentages of the page.
 */
export function PdfPages({ url, label, overlay, onPageClick, onLoaded }: {
  url: string; label: string; overlay?: (page: number) => ReactNode
  onPageClick?: (page: number, x: number, y: number) => void; onLoaded?: (pages: number) => void
}) {
  const { t } = useTranslation()
  const wrap = useRef<HTMLDivElement>(null)
  const [doc, setDoc] = useState<PDFDocumentProxy | null>(null)
  const [failed, setFailed] = useState(false)
  const [width, setWidth] = useState(0)
  const [sizes, setSizes] = useState<Record<number, PageInfo>>({})
  const loaded = useRef(onLoaded); loaded.current = onLoaded

  useEffect(() => {
    let cancelled = false
    let task: ReturnType<typeof getDocument> | null = null
    setDoc(null); setFailed(false); setSizes({})
    void (async () => {
      try {
        const r = await fetch(url, { credentials: 'same-origin' })
        if (!r.ok) throw new Error(String(r.status))
        const data = new Uint8Array(await r.arrayBuffer())
        task = getDocument({ data, useWasm: false, disableFontFace: true, enableXfa: false, stopAtErrors: false })
        const opened = await task.promise
        if (cancelled) return
        setDoc(opened); loaded.current?.(opened.numPages)
      } catch { if (!cancelled) setFailed(true) }
    })()
    return () => { cancelled = true; void task?.destroy() }
  }, [url])

  useEffect(() => {
    const el = wrap.current
    if (!el) return
    const measure = () => setWidth((w) => { const n = Math.floor(el.clientWidth); return Math.abs(n - w) > 2 ? n : w })
    measure()
    if (typeof ResizeObserver === 'undefined') return
    const ro = new ResizeObserver(measure)
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  const onSize = useRef((p: PageInfo) => setSizes((s) => (s[p.number]?.width === p.width && s[p.number]?.height === p.height ? s : { ...s, [p.number]: p }))).current

  return (
    <div ref={wrap} className="pdf-pages" aria-label={label} role="group">
      {failed && <div className="banner banner-error" role="alert">{t('viewer.failed')}</div>}
      {!doc && !failed && <p role="status">{t('viewer.loading')}</p>}
      {doc && width > 0 && Array.from({ length: doc.numPages }, (_, i) => i + 1).map((n) => (
        <div key={n} className="pdf-page" data-page={n} aria-label={t('viewer.pageN', { n, total: doc.numPages })} role="group"
          style={sizes[n] ? { aspectRatio: `${sizes[n].width} / ${sizes[n].height}` } : undefined}
          onClick={onPageClick ? (e) => {
            const r = e.currentTarget.getBoundingClientRect()
            onPageClick(n, (e.clientX - r.left) / r.width, (e.clientY - r.top) / r.height)
          } : undefined}>
          <PageCanvas doc={doc} number={n} width={width} onSize={onSize} />
          {overlay && <div className="pdf-overlay">{overlay(n)}</div>}
          <span className="pdf-page-n" aria-hidden="true">{n} / {doc.numPages}</span>
        </div>
      ))}
    </div>
  )
}
