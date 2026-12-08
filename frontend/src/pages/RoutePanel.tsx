import { useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { CircleCheck, Download, MapPin, PenLine, Plus, X } from 'lucide-react'
import { ApiError } from '../api/client'
import {
  useAddAssignment, useFinaliseRoute, useHandOver, useNewRevision, usePutRoute, useRejectDocument, useReleaseStage, useRemoveAssignment,
  useReplaceSigner, useResumeDocument, useReturnDocument, useRoute,
} from '../api/signing'
import type { AssignmentDto, DocumentDetail, Principal, RevisionDto, RouteMode, RouteView } from '../api/types'
import { Dialog } from '../components/Dialog'
import { PrincipalPicker } from '../components/PrincipalPicker'
import { currentLang } from '../i18n'
import { formatDateTime } from '../i18n/format'
import { errorMessage } from '../lib/errors'
import { FieldPlacer } from './FieldPlacer'

const ACTIVE = ['Assigned', 'Signed', 'Paused', 'Returned']
const fileUrl = (docId: string, fileId: string) => `/api/v1/documents/${docId}/files/${fileId}?disposition=attachment`
const Err = ({ e }: { e: unknown }) => {
  const { t } = useTranslation()
  return e ? <div className="banner banner-error" role="alert">{e instanceof ApiError ? errorMessage(t, e, 'route.errors') : t('common.error')}</div> : null
}

// ---- building the route (draft) -------------------------------------------------------------------------------

interface DraftSigner { userId: string; displayName: string; required: boolean }

/** Who signs, in stages. Used by the admin inside the confirm panel and by the creator to suggest signers. */
export function RouteDraft({ d, route }: { d: DocumentDetail; route: RouteView }) {
  const { t } = useTranslation()
  const put = usePutRoute(d.id)
  const current = route.current
  const fromServer = (): DraftSigner[][] =>
    current ? current.stages.map((s) => s.assignments.filter((a) => ACTIVE.includes(a.status)).map((a) => ({ userId: a.userId, displayName: a.displayName, required: a.required }))) : [[]]
  const [stages, setStages] = useState<DraftSigner[][]>(fromServer)
  const [mode, setMode] = useState<RouteMode>(current?.mode ?? 'Ordered')
  const [more, setMore] = useState(current ? !current.isFinal : false)
  const [dirty, setDirty] = useState(!current)
  const [picking, setPicking] = useState<number | null>(null)
  const [placing, setPlacing] = useState<AssignmentDto | null>(null)
  // After a save (or someone else's change) show what the server holds.
  useEffect(() => { if (!dirty) { setStages(fromServer()); if (current) { setMode(current.mode); setMore(!current.isFinal) } } }, [current?.concurrencyToken])   // eslint-disable-line react-hooks/exhaustive-deps

  const change = (next: DraftSigner[][]) => { setStages(next); setDirty(true); put.reset() }
  const taken = new Set(stages.flat().map((s) => s.userId))
  const canSave = stages.length > 0 && stages.every((s) => s.length > 0) && stages.flat().some((s) => s.required)
  const canPlace = route.permissions.canEdit
  const saved = current?.stages.flatMap((s) => s.assignments).filter((a) => ACTIVE.includes(a.status)) ?? []
  const missing = saved.filter((a) => a.required && !a.field?.confirmed).length

  function save(e?: FormEvent) {
    e?.preventDefault()
    put.mutate({ mode, isFinal: !more, stages: stages.map((s) => ({ signers: s.map((p) => ({ userId: p.userId, required: p.required })) })), expectedVersion: current?.concurrencyToken },
      { onSuccess: () => setDirty(false) })
  }

  return (
    <div className="route-draft">
      <h3>{t('route.whoSigns')}</h3>
      <p className="muted">{t(canPlace ? 'route.draftHelpAdmin' : 'route.draftHelpCreator')}</p>
      <ol className="route-stages">
        {stages.map((stage, i) => (
          <li key={i} className="route-stage">
            <div className="row-meta"><strong>{t('route.stageN', { n: i + 1 })}</strong>
              {stages.length > 1 && <button type="button" className="btn btn-secondary picked-x" aria-label={t('route.removeStage', { n: i + 1 })} onClick={() => change(stages.filter((_, j) => j !== i))}><X aria-hidden="true" size={16} /></button>}</div>
            <ul className="signer-list">
              {stage.map((p) => {
                const row = saved.find((a) => a.userId === p.userId)
                return (
                  <li key={p.userId}>
                    <span><strong>{p.displayName}</strong>{!p.required && <span className="muted"> · {t('route.optional')}</span>}
                      {!dirty && row && <span className="muted"> · {row.field?.confirmed ? t('route.spotPlaced', { page: row.field.page }) : row.field ? t('route.spotCheck') : t('route.spotMissing')}</span>}</span>
                    <span className="picked">
                      {!dirty && row && canPlace && (
                        <button type="button" className={row.field?.confirmed ? 'btn btn-secondary' : 'btn btn-primary'} onClick={() => setPlacing(row)}>
                          <MapPin aria-hidden="true" size={16} />{t(row.field?.confirmed ? 'route.moveSpot' : 'route.placeSpot')}</button>
                      )}
                      <button type="button" className="btn btn-secondary picked-x" aria-label={t('route.removeNamed', { name: p.displayName })}
                        onClick={() => change(stages.map((s, j) => (j === i ? s.filter((x) => x.userId !== p.userId) : s)))}><X aria-hidden="true" size={16} /></button>
                    </span>
                  </li>
                )
              })}
            </ul>
            {picking === i
              ? <PrincipalPicker label={t('route.searchPerson')} kinds={['User']} value={null}
                  onChange={(p: Principal | null) => { if (p && !taken.has(p.id)) change(stages.map((s, j) => (j === i ? [...s, { userId: p.id, displayName: p.displayName, required: true }] : s))); setPicking(null) }} />
              : <button type="button" className="btn btn-secondary" onClick={() => setPicking(i)}><Plus aria-hidden="true" size={16} />{t('route.addPerson')}</button>}
          </li>
        ))}
      </ol>
      <div><button type="button" className="btn btn-secondary" onClick={() => change([...stages, []])}><Plus aria-hidden="true" size={16} />{t('route.addStage')}</button></div>
      {stages.length > 1 && (
        <div className="field"><label htmlFor={`route-mode-${d.id}`}>{t('route.mode')}</label>
          <select id={`route-mode-${d.id}`} value={mode} onChange={(e) => { setMode(e.target.value as RouteMode); setDirty(true) }}>
            {(['Ordered', 'AnyOrder', 'Manual'] as const).map((m) => <option key={m} value={m}>{t(`route.modes.${m}`)}</option>)}
          </select></div>
      )}
      <label className="check"><input type="checkbox" checked={more} onChange={(e) => { setMore(e.target.checked); setDirty(true) }} /><span>{t('route.moreLater')}</span></label>
      <Err e={put.error} />
      {dirty
        ? <div className="form-actions"><button type="button" className="btn btn-primary" disabled={!canSave || put.isPending} onClick={() => save()}>{t('route.saveSigners')}</button>
            {!canSave && <span className="muted">{t('route.needOne')}</span>}</div>
        : canPlace && missing > 0 && <p className="banner" role="status">{t('route.spotsMissing', { count: missing })}</p>}
      {placing && current && <FieldPlacer docId={d.id} revision={current} assignment={placing} onClose={() => setPlacing(null)} />}
    </div>
  )
}

// ---- small dialogs --------------------------------------------------------------------------------------------

function ReasonDialog({ title, help, submitLabel, withPerson, pending, error, onSubmit, onClose }: {
  title: string; help?: string; submitLabel: string; withPerson?: string; pending: boolean; error: unknown
  onSubmit: (reason: string, person: Principal | null) => void; onClose: () => void
}) {
  const { t } = useTranslation()
  const [reason, setReason] = useState('')
  const [person, setPerson] = useState<Principal | null>(null)
  return (
    <Dialog title={title} onClose={onClose}>
      <form className="form" onSubmit={(e) => { e.preventDefault(); if (reason.trim() && (!withPerson || person)) onSubmit(reason.trim(), person) }}>
        {help && <p className="muted">{help}</p>}
        {withPerson && <PrincipalPicker label={withPerson} kinds={['User']} value={person} onChange={setPerson} />}
        <div className="field"><label htmlFor="reason-text">{t('route.reason')}</label>
          <textarea id="reason-text" rows={3} maxLength={1000} required value={reason} onChange={(e) => setReason(e.target.value)} /></div>
        <Err e={error} />
        <div className="form-actions"><button type="button" className="btn btn-secondary" onClick={onClose}>{t('common.cancel')}</button>
          <button type="submit" className="btn btn-primary" disabled={pending || !reason.trim() || (!!withPerson && !person)}>{submitLabel}</button></div>
      </form>
    </Dialog>
  )
}

/** Return, reject, hand over: the signer's other choices (D-039). One confirmation step each. */
export function SignerOptions({ docId, route, onDone }: { docId: string; route: RouteView; onDone?: () => void }) {
  const { t } = useTranslation()
  const ret = useReturnDocument(docId), rej = useRejectDocument(docId), hand = useHandOver(docId)
  const [open, setOpen] = useState<'return' | 'reject' | 'handOver' | null>(null)
  const mine = route.myAssignment
  if (!mine || !(mine.canReturn || mine.canReject || mine.canHandOver)) return null
  const close = () => { setOpen(null); ret.reset(); rej.reset(); hand.reset() }
  const done = () => { close(); onDone?.() }
  return (
    <details className="other-options">
      <summary>{t('route.otherOptions')}</summary>
      <div className="doc-actions">
        {mine.canReturn && <button type="button" className="btn btn-secondary" onClick={() => setOpen('return')}>{t('route.returnForCorrection')}</button>}
        {mine.canHandOver && <button type="button" className="btn btn-secondary" onClick={() => setOpen('handOver')}>{t('route.handOver')}</button>}
        {mine.canReject && <button type="button" className="btn btn-secondary" onClick={() => setOpen('reject')}>{t('route.reject')}</button>}
      </div>
      {open === 'return' && <ReasonDialog title={t('route.returnForCorrection')} help={t('route.returnHelp')} submitLabel={t('route.returnSubmit')} pending={ret.isPending} error={ret.error}
        onClose={close} onSubmit={(reason) => ret.mutate({ reason }, { onSuccess: done })} />}
      {open === 'reject' && <ReasonDialog title={t('route.reject')} help={t('route.rejectHelp')} submitLabel={t('route.rejectSubmit')} pending={rej.isPending} error={rej.error}
        onClose={close} onSubmit={(reason) => rej.mutate({ reason }, { onSuccess: done })} />}
      {open === 'handOver' && <ReasonDialog title={t('route.handOver')} help={t('route.handOverHelp')} submitLabel={t('route.handOverSubmit')} withPerson={t('route.handOverTo')}
        pending={hand.isPending} error={hand.error} onClose={close}
        onSubmit={(reason, person) => hand.mutate({ assignmentId: mine.id, userId: person!.id, reason }, { onSuccess: done })} />}
    </details>
  )
}

// ---- the route as it runs -------------------------------------------------------------------------------------

function StageList({ d, revision, route, live }: { d: DocumentDetail; revision: RevisionDto; route: RouteView; live: boolean }) {
  const { t } = useTranslation()
  const lang = currentLang()
  const release = useReleaseStage(d.id), replace = useReplaceSigner(d.id), remove = useRemoveAssignment(d.id)
  const [placing, setPlacing] = useState<AssignmentDto | null>(null)
  const [dialog, setDialog] = useState<{ kind: 'replace' | 'remove'; a: AssignmentDto } | null>(null)
  const canEdit = live && route.permissions.canEdit
  const close = () => { setDialog(null); replace.reset(); remove.reset() }
  return (
    <>
      <ol className="route-stages">
        {revision.stages.map((s) => (
          <li key={s.id} className="route-stage">
            <div className="row-meta"><strong>{s.name ?? t('route.stageN', { n: s.order })}</strong>
              <span className="chip chip-type">{t(s.released ? 'route.stageOpen' : 'route.stageNotOpen')}</span>
              {live && route.permissions.canRelease && !s.released && (
                <button type="button" className="btn btn-secondary" disabled={release.isPending} onClick={() => release.mutate({ stageId: s.id, expectedVersion: revision.concurrencyToken })}>{t('route.openStage')}</button>
              )}</div>
            <ul className="signer-list">
              {s.assignments.map((a) => (
                <li key={a.id} data-state={a.state}>
                  <span>
                    <strong className={ACTIVE.includes(a.status) ? undefined : 'strike'}>{a.displayName}</strong>
                    <span className="muted"> · {t(`route.state.${a.state}`)}{a.signedAt ? ` · ${formatDateTime(a.signedAt, lang)}` : ''}{!a.required ? ` · ${t('route.optional')}` : ''}</span>
                    {a.handedOverFromDisplayName && <span className="muted"> · {t('route.tookOverFrom', { name: a.handedOverFromDisplayName })}</span>}
                    {a.replacedByDisplayName && <span className="muted"> · {t('route.passedTo', { name: a.replacedByDisplayName })}</span>}
                    {a.changeReason && <span className="muted"> — {a.changeReason}</span>}
                    {canEdit && ACTIVE.includes(a.status) && a.status !== 'Signed' && !a.field?.confirmed && <span className="field-error"> · {t(a.field ? 'route.spotCheck' : 'route.spotMissing')}</span>}
                  </span>
                  {canEdit && ACTIVE.includes(a.status) && a.status !== 'Signed' && (
                    <span className="picked">
                      {/* One clear next step: a missing spot is the only button shown up front; the rest sits under "Change". */}
                      {!a.field?.confirmed && <button type="button" className="btn btn-primary" onClick={() => setPlacing(a)}><MapPin aria-hidden="true" size={16} />{t('route.placeSpot')}</button>}
                      <details className="row-change">
                        <summary aria-label={t('route.changeNamed', { name: a.displayName })}>{t('route.change')}</summary>
                        <span className="picked">
                          {a.field?.confirmed && <button type="button" className="btn btn-secondary" onClick={() => setPlacing(a)}><MapPin aria-hidden="true" size={16} />{t('route.moveSpot')}</button>}
                          <button type="button" className="btn btn-secondary" onClick={() => setDialog({ kind: 'replace', a })}>{t('route.replace')}</button>
                          <button type="button" className="btn btn-secondary" onClick={() => setDialog({ kind: 'remove', a })}>{t('route.remove')}</button>
                        </span>
                      </details>
                    </span>
                  )}
                </li>
              ))}
            </ul>
          </li>
        ))}
      </ol>
      <Err e={release.error} />
      {placing && <FieldPlacer docId={d.id} revision={revision} assignment={placing} onClose={() => setPlacing(null)} />}
      {dialog?.kind === 'replace' && <ReasonDialog title={t('route.replaceTitle', { name: dialog.a.displayName })} submitLabel={t('route.replace')} withPerson={t('route.replaceWith')}
        pending={replace.isPending} error={replace.error} onClose={close}
        onSubmit={(reason, person) => replace.mutate({ assignmentId: dialog.a.id, userId: person!.id, reason, expectedVersion: revision.concurrencyToken }, { onSuccess: close })} />}
      {dialog?.kind === 'remove' && <ReasonDialog title={t('route.removeTitle', { name: dialog.a.displayName })} submitLabel={t('route.remove')}
        pending={remove.isPending} error={remove.error} onClose={close}
        onSubmit={(reason) => remove.mutate({ assignmentId: dialog.a.id, reason, expectedVersion: revision.concurrencyToken }, { onSuccess: close })} />}
    </>
  )
}

function AddSigner({ d, revision }: { d: DocumentDetail; revision: RevisionDto | null }) {
  const { t } = useTranslation()
  const add = useAddAssignment(d.id), fresh = useNewRevision(d.id)
  const [open, setOpen] = useState(false)
  const [person, setPerson] = useState<Principal | null>(null)
  const [stage, setStage] = useState('')
  if (!open) return <div><button type="button" className="btn btn-secondary" onClick={() => setOpen(true)}><Plus aria-hidden="true" size={16} />{t(revision ? 'route.addSigner' : 'route.addSignerAfterCompletion')}</button></div>
  const done = () => { setOpen(false); setPerson(null) }
  return (
    <form className="signer-add" onSubmit={(e) => {
      e.preventDefault()
      if (!person) return
      if (revision) add.mutate({ userId: person.id, stageId: stage || undefined, required: true, expectedVersion: revision.concurrencyToken }, { onSuccess: done })
      else fresh.mutate({ signers: [{ userId: person.id, required: true }] }, { onSuccess: done })
    }}>
      {!revision && <p className="muted">{t('route.newRevisionHelp')}</p>}
      <PrincipalPicker label={t('route.searchPerson')} kinds={['User']} value={person} onChange={setPerson} />
      {revision && (
        <div className="field"><label htmlFor={`add-stage-${d.id}`}>{t('route.addToStage')}</label>
          <select id={`add-stage-${d.id}`} value={stage} onChange={(e) => setStage(e.target.value)}>
            <option value="">{t('route.newLastStage')}</option>
            {revision.stages.map((s) => <option key={s.id} value={s.id}>{s.name ?? t('route.stageN', { n: s.order })}</option>)}
          </select></div>
      )}
      <Err e={add.error ?? fresh.error} />
      <div className="form-actions"><button type="button" className="btn btn-secondary" onClick={done}>{t('common.cancel')}</button>
        <button type="submit" className="btn btn-primary" disabled={!person || add.isPending || fresh.isPending}>{t('route.addSigner')}</button></div>
    </form>
  )
}

/** Electronic signing for one document: the single next step first, then who signs, then the record. */
export function RoutePanel({ d }: { d: DocumentDetail }) {
  const { t } = useTranslation()
  const lang = currentLang()
  const q = useRoute(d.id)
  const finalise = useFinaliseRoute(d.id), resume = useResumeDocument(d.id), ret = useReturnDocument(d.id)
  const [returning, setReturning] = useState(false)
  if (q.isPending) return <p role="status">{t('common.loading')}</p>
  if (q.isError) return <div className="banner banner-error" role="alert">{t('common.error')}</div>
  const route = q.data
  const cur = route.current
  const shown = cur ?? route.history[0] ?? null
  if (d.status === 'Draft') {
    if (!route.permissions.canSuggest) return null
    return <section className="card inline-card route-panel" aria-labelledby="route-h"><h2 id="route-h">{t('route.title')}</h2><RouteDraft d={d} route={route} /></section>
  }
  if (!shown) return null
  const all = shown.stages.flatMap((s) => s.assignments)
  const waiting = all.filter((a) => a.state === 'to_sign').map((a) => a.displayName)
  const returned = all.find((a) => a.state === 'returned') ?? null
  const rejected = all.find((a) => a.state === 'rejected') ?? null
  const mine = route.myAssignment
  const latest = d.versions.reduce((m, v) => (v.number > m.number ? v : m), d.versions[0])
  const finals = latest.files.filter((f) => f.role === 'FinalPdf')
  const finalPdf = finals[finals.length - 1], evidence = latest.files.filter((f) => f.role === 'EvidenceJson').at(-1)

  return (
    <section className="card inline-card route-panel" aria-labelledby="route-h">
      <h2 id="route-h">{t('route.title')}</h2>

      {d.status === 'InProgress' && (
        <>
          {mine?.canSign && (
            <div className="doc-actions"><Link className="btn btn-primary" to={`/documents/${d.id}/sign`}><PenLine aria-hidden="true" size={16} />{t('route.readAndSign')}</Link></div>
          )}
          {mine && !mine.canSign && mine.signBlockedReason === 'not_released' && <p className="banner" role="status">{t('route.notYourTurn')}</p>}
          {mine && !mine.canSign && mine.signBlockedReason === 'field_missing' && <p className="banner" role="status">{t('route.waitingForSpot')}</p>}
          {cur?.allCurrentSigned && !cur.isFinal
            ? (
              <div className="banner" role="status">{t('route.notFinal')}
                {route.permissions.canFinalise && <> <button type="button" className="btn btn-primary" disabled={finalise.isPending}
                  onClick={() => finalise.mutate({ isFinal: true, expectedVersion: cur.concurrencyToken })}>{t('route.markFinal')}</button></>}
              </div>
            )
            : waiting.length > 0 ? <p>{t('route.waitingOn', { names: waiting.join(', ') })}</p> : <p className="muted">{t('route.nobodyOpen')}</p>}
          <Err e={finalise.error} />
        </>
      )}
      {d.status === 'Finalising' && <p className="banner" role="status">{t('route.finalising')}</p>}
      {d.status === 'ReturnedForCorrection' && (
        <>
          <div className="banner" role="status">{returned ? t('route.returnedBy', { name: returned.displayName, reason: returned.changeReason ?? '' }) : t('route.returnedByAdmin')}</div>
          {route.permissions.canResume && (
            <>
              <p className="muted">{t('route.returnedAdminHelp')}</p>
              <div className="doc-actions"><button type="button" className="btn btn-secondary" disabled={resume.isPending} onClick={() => resume.mutate({})}>{t('route.resume')}</button></div>
              <Err e={resume.error} />
            </>
          )}
        </>
      )}
      {d.status === 'Rejected' && <div className="banner banner-error" role="status">{t('route.rejectedBy', { name: rejected?.displayName ?? '', reason: rejected?.changeReason ?? '' })}</div>}
      {d.status === 'Completed' && (
        <>
          <p><CircleCheck aria-hidden="true" size={16} /> {t('route.completed', { when: shown.closedAt ? formatDateTime(shown.closedAt, lang) : '' })}</p>
          <div className="doc-actions">
            {finalPdf && <a className="btn btn-primary" href={fileUrl(d.id, finalPdf.id)} download><Download aria-hidden="true" size={16} />{t('route.downloadSigned')}</a>}
            {evidence && <a className="btn btn-secondary" href={fileUrl(d.id, evidence.id)} download>{t('route.downloadEvidence')}</a>}
          </div>
          <p className="muted note">{t('route.meaning')}</p>
        </>
      )}

      <StageList d={d} revision={shown} route={route} live={!!cur} />
      {cur && route.permissions.canEdit && <AddSigner d={d} revision={cur} />}
      {!cur && route.permissions.canStartNewRevision && <AddSigner d={d} revision={null} />}
      {d.status === 'InProgress' && <SignerOptions docId={d.id} route={route} />}
      {d.status === 'InProgress' && route.permissions.canReturn && !mine?.canReturn && (
        <details className="other-options"><summary>{t('route.otherOptions')}</summary>
          <div className="doc-actions"><button type="button" className="btn btn-secondary" onClick={() => setReturning(true)}>{t('route.returnForCorrection')}</button></div></details>
      )}
      {returning && <ReasonDialog title={t('route.returnForCorrection')} help={t('route.returnHelp')} submitLabel={t('route.returnSubmit')} pending={ret.isPending} error={ret.error}
        onClose={() => { setReturning(false); ret.reset() }} onSubmit={(reason) => ret.mutate({ reason }, { onSuccess: () => setReturning(false) })} />}
      {route.history.length > (cur ? 0 : 1) && (
        <details className="paper-record"><summary>{t('route.earlier')}</summary>
          {route.history.filter((r) => r.id !== shown.id).map((r) => (
            <div key={r.id}><p className="muted">{t('route.revisionLine', { n: r.number, v: r.versionNumber, reason: t(`route.closed.${r.closedReason ?? 'completed'}`) })}</p>
              <StageList d={d} revision={r} route={route} live={false} /></div>
          ))}
        </details>
      )}
    </section>
  )
}
