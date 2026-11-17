import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ApiError } from '../api/client'
import { usePlaceField } from '../api/signing'
import type { AssignmentDto, FieldBox, RevisionDto } from '../api/types'
import { Dialog } from '../components/Dialog'
import { PdfPages } from '../components/PdfPages'
import { PRESETS, centredAt, fit, preset, type Preset } from '../lib/field'
import { errorMessage } from '../lib/errors'

const pct = (v: number) => `${(v * 100).toFixed(3)}%`
export const boxStyle = (b: FieldBox) => ({ left: pct(b.x), top: pct(b.y), width: pct(b.w), height: pct(b.h) })

/** Admin places one signer's signature spot: tap the page, drag to move, drag the corner to resize; or use the lists (keyboard). */
export function FieldPlacer({ docId, revision, assignment, onClose }: { docId: string; revision: RevisionDto; assignment: AssignmentDto; onClose: () => void }) {
  const { t } = useTranslation()
  const place = usePlaceField(docId)
  const [box, setBox] = useState<FieldBox | null>(assignment.field ? { page: assignment.field.page, x: assignment.field.x, y: assignment.field.y, w: assignment.field.w, h: assignment.field.h } : null)
  const [pages, setPages] = useState(revision.pageCount ?? 1)
  const [where, setWhere] = useState<Preset>('bottomRight')
  const drag = useRef<{ id: number; mode: 'move' | 'size'; startX: number; startY: number; orig: FieldBox; rect: DOMRect } | null>(null)
  const others = revision.stages.flatMap((s) => s.assignments).filter((a) => a.id !== assignment.id && a.field && ['Assigned', 'Signed', 'Paused', 'Returned'].includes(a.status))
  const url = `/api/v1/documents/${docId}/files/${revision.basePdfFileId}?disposition=inline`

  function start(e: React.PointerEvent<HTMLElement>, mode: 'move' | 'size') {
    if (!box) return
    const pageEl = e.currentTarget.closest('.pdf-page')
    if (!pageEl) return
    e.preventDefault(); e.stopPropagation()
    e.currentTarget.setPointerCapture?.(e.pointerId)
    drag.current = { id: e.pointerId, mode, startX: e.clientX, startY: e.clientY, orig: box, rect: pageEl.getBoundingClientRect() }
  }
  function move(e: React.PointerEvent<HTMLElement>) {
    const d = drag.current
    if (!d || d.id !== e.pointerId) return
    e.preventDefault()
    const dx = (e.clientX - d.startX) / d.rect.width, dy = (e.clientY - d.startY) / d.rect.height
    setBox(d.mode === 'move' ? fit({ ...d.orig, x: d.orig.x + dx, y: d.orig.y + dy })
      : fit({ ...d.orig, w: Math.min(d.orig.w + dx, 1 - d.orig.x), h: Math.min(d.orig.h + dy, 1 - d.orig.y) }))
  }
  function end(e: React.PointerEvent<HTMLElement>) { if (drag.current?.id === e.pointerId) drag.current = null }

  function save() {
    if (!box) return
    place.mutate({ ...box, assignmentId: assignment.id, expectedVersion: revision.concurrencyToken }, { onSuccess: onClose })
  }

  return (
    <Dialog title={t('place.title', { name: assignment.displayName })} onClose={onClose}>
      <div className="placer">
        <p className="muted">{t('place.help')}</p>
        <div className="field-row placer-keys">
          <div className="field"><label htmlFor="place-page">{t('place.page')}</label>
            <input id="place-page" type="number" min={1} max={pages} value={box?.page ?? 1}
              onChange={(e) => { const n = Math.min(pages, Math.max(1, Number(e.target.value) || 1)); setBox(box ? { ...box, page: n } : preset(n, where)) }} /></div>
          <div className="field"><label htmlFor="place-where">{t('place.position')}</label>
            <select id="place-where" value={where} onChange={(e) => { const p = e.target.value as Preset; setWhere(p); setBox(preset(box?.page ?? 1, p, box?.w, box?.h)) }}>
              {PRESETS.map((p) => <option key={p} value={p}>{t(`place.presets.${p}`)}</option>)}
            </select></div>
          <button type="button" className="btn btn-secondary" onClick={() => setBox(preset(box?.page ?? 1, where, box?.w, box?.h))}>{t('place.usePosition')}</button>
        </div>
        <div className="placer-doc">
          {revision.basePdfFileId && (
            <PdfPages url={url} label={t('place.document')} onLoaded={setPages}
              onPageClick={(page, x, y) => setBox(centredAt(page, x, y, box?.w, box?.h))}
              overlay={(n) => (
                <>
                  {others.filter((a) => a.field!.page === n).map((a) => (
                    <div key={a.id} className="spot spot-other" style={boxStyle(a.field!)}><span>{a.displayName}</span></div>
                  ))}
                  {box?.page === n && (
                    <div className="spot spot-edit" style={boxStyle(box)} data-testid="spot"
                      onClick={(e) => e.stopPropagation()} onPointerDown={(e) => start(e, 'move')} onPointerMove={move} onPointerUp={end} onPointerCancel={end}>
                      <span>{assignment.displayName}</span>
                      <span className="spot-handle" aria-hidden="true" onPointerDown={(e) => start(e, 'size')} onPointerMove={move} onPointerUp={end} onPointerCancel={end} />
                    </div>
                  )}
                </>
              )} />
          )}
        </div>
        {place.isError && <div className="banner banner-error" role="alert">{place.error instanceof ApiError ? errorMessage(t, place.error, 'route.errors') : t('common.error')}</div>}
        <div className="form-actions placer-actions">
          <span className="muted" role="status">{box ? t('place.chosen', { page: box.page }) : t('place.none')}</span>
          <button type="button" className="btn btn-secondary" onClick={onClose}>{t('common.cancel')}</button>
          <button type="button" className="btn btn-primary" disabled={!box || place.isPending} onClick={save}>{t('place.save')}</button>
        </div>
      </div>
    </Dialog>
  )
}
