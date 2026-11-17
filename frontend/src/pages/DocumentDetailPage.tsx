import { useRef, useState, type FormEvent, type ReactNode } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ChevronRight, Download, FilePlus2, FileText, CircleCheck } from 'lucide-react'
import { ApiError, newIdempotencyKey } from '../api/client'
import { useActivity, useAddVersion, useConfirmDocument, useDocument } from '../api/hooks'
import type { ActivityItem, Classification, DocumentDetail, Principal, VersionDto } from '../api/types'
import { PrincipalPicker } from '../components/PrincipalPicker'
import { StatusChip } from '../components/StatusChip'
import { Tabs } from '../components/Tabs'
import { TypeChip } from '../components/TypeChip'
import { currentLang } from '../i18n'
import { formatDate, formatDateTime } from '../i18n/format'
import { errorMessage } from '../lib/errors'
import { AccessPanel } from './AccessPanel'
import NotFoundPage from './NotFoundPage'
import { PaperPanel, SignersEditor } from './PaperPanel'
import { RouteDraft, RoutePanel } from './RoutePanel'
import { useRoute } from '../api/signing'

const CLASSIFICATIONS: Classification[] = ['GeneralInternal', 'DepartmentRestricted', 'Confidential', 'HighlyRestricted']
type Tab = 'details' | 'activity' | 'versions' | 'access'
const fileUrl = (docId: string, fileId: string, disposition: 'inline' | 'attachment') => `/api/v1/documents/${docId}/files/${fileId}?disposition=${disposition}`
const shortHash = (h: string | null) => (h ? `${h.slice(0, 8)}…${h.slice(-6)}` : '—')
const sizeText = (b: number) => (b >= 1024 * 1024 ? `${(b / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`)

function Field({ label, children }: { label: string; children: ReactNode }) {
  return <div className="kv"><dt>{label}</dt><dd>{children}</dd></div>
}

function DetailsTab({ d }: { d: DocumentDetail }) {
  const { t, i18n } = useTranslation()
  const th = i18n.language === 'th'
  const lang = currentLang()
  const latest = d.versions.reduce<VersionDto | undefined>((m, v) => (!m || v.number > m.number ? v : m), undefined)
  const source = latest?.files[0]?.originalFilename
  return (
    <dl className="kvs">
      <Field label={t('detail.reference')}><span className="num">{d.reference}</span></Field>
      <Field label={t('detail.type')}>{th ? d.typeNameTh : d.typeNameEn}</Field>
      <Field label={t('detail.department')}>{th ? d.departmentNameTh : d.departmentNameEn}</Field>
      <Field label={t('detail.documentDate')}>{d.documentDate ? formatDate(d.documentDate, lang) : <em>{t('common.unknown')}</em>}</Field>
      <Field label={t('detail.received')}>{formatDateTime(d.createdAt, lang)}</Field>
      <Field label={t('detail.due')}>{d.dueDate ? formatDate(d.dueDate, lang) : '—'}</Field>
      <Field label={t('detail.classification')}>
        {t(`classification.${d.classification}`)}
        <span className="muted note">{t('detail.classificationNote')}</span>
      </Field>
      <Field label={t('detail.origin')}>{t(`provenance.${d.provenance}`)}</Field>
      <Field label={t('detail.method')}>{t(`method.${d.signatureMethod}`)}</Field>
      <Field label={t('detail.creator')}>{d.creatorDisplayName}</Field>
      <Field label={t('detail.owner')}>{d.ownerDisplayName}</Field>
      {source && <Field label={t('detail.source')}><span className="wrap-any">{source}</span></Field>}
      <Field label={t('detail.tags')}>
        {d.tags.length ? <span className="chips">{d.tags.map((x) => <span key={x} className="chip chip-type">{x}</span>)}</span> : '—'}
        <span className="muted note">{t('detail.tagsNote')}</span>
      </Field>
      {d.description && <Field label={t('detail.description')}><span className="wrap-any">{d.description}</span></Field>}
    </dl>
  )
}

function activityDetail(a: ActivityItem, t: (k: string, o?: Record<string, unknown>) => string): string | null {
  const s = a.summary as Record<string, unknown>
  const parts: string[] = []
  if (typeof s.version === 'number' || typeof s.version === 'string') parts.push(t('detail.activityVersion', { n: String(s.version) }))
  if (typeof s.classification === 'string' && s.classification) parts.push(t(`classification.${s.classification}`, { defaultValue: String(s.classification) }))
  if (typeof s.signatureMethod === 'string' && s.signatureMethod) parts.push(t(`method.${s.signatureMethod}`, { defaultValue: String(s.signatureMethod) }))
  return parts.length ? parts.join(' · ') : null
}

function ActivityTab({ id }: { id: string }) {
  const { t, i18n } = useTranslation()
  const q = useActivity(id)
  if (q.isPending) return <p role="status">{t('common.loading')}</p>
  if (q.isError) return <div className="banner banner-error" role="alert">{t('common.error')}</div>
  if (q.data.length === 0) return <p className="muted">{t('detail.noActivity')}</p>
  return (
    <>
      <ol className="plain timeline">
        {q.data.map((a, i) => {
          const known = i18n.exists(`activity.${a.eventType}`)
          const extra = activityDetail(a, t as never)
          return (
            <li key={`${a.occurredAt}-${i}`}>
              <strong>{known ? t(`activity.${a.eventType}`) : a.eventType}</strong>
              {extra && <span className="muted"> · {extra}</span>}
              <div className="muted">{a.actorDisplayName ?? t('detail.system')} · <time dateTime={a.occurredAt}>{formatDateTime(a.occurredAt, currentLang())}</time></div>
            </li>
          )
        })}
      </ol>
      <p className="muted note">{t('detail.openedNote')}</p>
    </>
  )
}

function VersionsTab({ d }: { d: DocumentDetail }) {
  const { t } = useTranslation()
  const versions = [...d.versions].sort((a, b) => b.number - a.number)
  return (
    <ul className="plain versions">
      {versions.map((v: VersionDto, i) => (
        <li key={v.id} className="card">
          <div className="row-meta">
            <strong>{t('detail.versionN', { n: v.number })}</strong>
            {i === 0 && <span className="chip chip-type">{t('detail.latest')}</span>}
            <span className="muted">{formatDateTime(v.createdAt, currentLang())} · {v.createdByDisplayName}</span>
          </div>
          <div className="muted">{t('detail.manifest')}: <code title={v.manifestSha256 ?? undefined}>{shortHash(v.manifestSha256)}</code></div>
          <ul className="plain">
            {v.files.map((f) => (
              <li key={f.id} className="file">
                <FileText aria-hidden="true" size={16} />
                <span className="wrap-any">{f.originalFilename}</span>
                {f.role !== 'BasePdf' && <span className="chip chip-type">{t(`detail.fileRole.${f.role}`)}</span>}
                <span className="muted num">{sizeText(f.sizeBytes)}{f.pageCount ? ` · ${t('detail.pages', { count: f.pageCount })}` : ''}</span>
                <span className="muted">{f.hasExtractableText ? t('detail.textYes') : t('detail.textNo')}</span>
                <code title={f.sha256 ?? undefined}>{shortHash(f.sha256)}</code>
                <a className="btn btn-secondary" href={fileUrl(d.id, f.id, 'attachment')} download aria-label={t('detail.downloadFile', { name: f.originalFilename })}>
                  <Download aria-hidden="true" size={16} />{t('detail.download')}
                </a>
              </li>
            ))}
          </ul>
        </li>
      ))}
    </ul>
  )
}

function AddVersionPanel({ d }: { d: DocumentDetail }) {
  const { t } = useTranslation()
  const add = useAddVersion(d.id)
  const [file, setFile] = useState<File | null>(null)
  const [missing, setMissing] = useState(false)
  const [done, setDone] = useState<number | null>(null)
  const keyRef = useRef(newIdempotencyKey())   // one key per file choice; reused on retry
  function submit(e: FormEvent) {
    e.preventDefault()
    if (!file) { setMissing(true); return }
    add.mutate({ file, idempotencyKey: keyRef.current }, {
      onSuccess: (v) => { setDone(v.number); setFile(null); keyRef.current = newIdempotencyKey() },
    })
  }
  let err: string | null = null
  if (add.error instanceof ApiError) {
    const reason = (add.error.body as { reason?: string } | null)?.reason
    err = add.error.type === 'upload_rejected' && reason && t(`form.errors.file.${reason}`, { defaultValue: '' })
      ? t(`form.errors.file.${reason}`)
      : errorMessage(t, add.error, 'detail.versionErrors')
  } else if (add.error) err = t('common.error')
  return (
    <form className="card inline-card" onSubmit={submit} noValidate aria-labelledby="addv-h">
      <h3 id="addv-h">{t('detail.addVersion')}</h3>
      <p className="muted">{t('detail.addVersionHelp')}</p>
      <div className="field">
        <label htmlFor="addv-file">{t('form.file.label')}</label>
        <input id="addv-file" type="file" accept="application/pdf" aria-invalid={missing && !file ? true : undefined}
          onChange={(e) => { setFile(e.target.files?.[0] ?? null); setMissing(false); setDone(null); keyRef.current = newIdempotencyKey(); add.reset() }} />
        {missing && !file && <span className="field-error">{t('form.errors.file.required')}</span>}
      </div>
      {err && <div className="banner banner-error" role="alert">{err}</div>}
      {done !== null && <div className="banner" role="status">{t('detail.versionAdded', { n: done })}</div>}
      <div className="form-actions"><button type="submit" className="btn btn-primary" disabled={add.isPending}>{add.isPending ? t('form.submitting') : t('detail.addVersionSubmit')}</button></div>
    </form>
  )
}

function ConfirmPanel({ d }: { d: DocumentDetail }) {
  const { t } = useTranslation()
  const confirm = useConfirmDocument(d.id)
  const [classification, setClassification] = useState<Classification>(d.classification)
  const [owner, setOwner] = useState<Principal | null>(null)
  const [changingOwner, setChangingOwner] = useState(false)
  // D-034: an explicit Electronic/Physical choice when the type allows both; physical-only types and imported records have none.
  const alreadySigned = d.signatureMethod === 'AlreadySigned'
  const choose = !alreadySigned && d.typeElectronicSigningEligible
  const [method, setMethod] = useState<'Electronic' | 'Physical' | null>(null)
  const [methodMissing, setMethodMissing] = useState(false)
  const route = useRoute(d.id, choose)
  const suggested = !!route.data?.current   // the creator proposed signers for electronic signing; the admin still chooses (D-034: no default)
  function submit(e: FormEvent) {
    e.preventDefault()
    if (choose && !method) { setMethodMissing(true); return }
    confirm.mutate({
      classification, ownerId: owner && owner.id !== d.ownerId ? owner.id : undefined, expectedVersion: d.concurrencyToken,
      ...(choose && method ? { signatureMethod: method } : {}),
    })
  }
  const err = confirm.error instanceof ApiError ? errorMessage(t, confirm.error, 'detail.confirmErrors') : confirm.isError ? t('common.error') : null
  const stale = confirm.error instanceof ApiError && confirm.error.type === 'concurrency'
  return (
    <form className="card inline-card confirm-panel" onSubmit={submit} aria-labelledby="confirm-h">
      <h2 id="confirm-h">{t('detail.confirmTitle')}</h2>
      <p className="muted">{t('detail.confirmHelp')}</p>
      <div className="field">
        <label htmlFor="confirm-class">{t('detail.classification')}</label>
        <select id="confirm-class" value={classification} onChange={(e) => setClassification(e.target.value as Classification)}>
          {CLASSIFICATIONS.map((c) => <option key={c} value={c}>{t(`classification.${c}`)}</option>)}
        </select>
        <span className="muted">{t('detail.classificationNote')}</span>
      </div>
      {choose ? (
        <fieldset className="radios" aria-describedby={['confirm-method-note', methodMissing ? 'confirm-method-err' : ''].filter(Boolean).join(' ')}>
          <legend>{t('detail.method')}</legend>
          {(['Electronic', 'Physical'] as const).map((m) => (
            <label key={m} className="check">
              <input type="radio" name="confirm-method" value={m} checked={method === m} aria-invalid={methodMissing ? true : undefined}
                onChange={() => { setMethod(m); setMethodMissing(false) }} />
              <span>{t(`method.${m}`)}</span>
            </label>
          ))}
          <p id="confirm-method-note" className="muted">{t('detail.methodNote')}</p>
          {suggested && method !== 'Electronic' && <p className="muted">{t('detail.routeSuggested')}</p>}
          {methodMissing && <span id="confirm-method-err" className="field-error">{t('detail.methodRequired')}</span>}
        </fieldset>
      ) : (
        <div className="field">
          <span className="field-label">{t('detail.method')}</span>
          <span>{alreadySigned ? t('detail.methodAlreadySigned') : t('detail.methodPhysicalOnly')}</span>
        </div>
      )}
      {!alreadySigned && (method === 'Physical' || !choose) && <SignersEditor docId={d.id} canEdit help={t('paper.needSigners')} />}
      {choose && method === 'Electronic' && route.data && <RouteDraft d={d} route={route.data} />}
      {changingOwner
        ? <PrincipalPicker label={t('detail.owner')} kinds={['User']} value={owner} onChange={setOwner} />
        : (
          <div className="field">
            <span className="field-label">{t('detail.owner')}</span>
            <span className="picked"><strong>{d.ownerDisplayName}</strong>
              <button type="button" className="btn btn-secondary" onClick={() => setChangingOwner(true)}>{t('detail.changeOwner')}</button></span>
          </div>
        )}
      {err && (
        <div className="banner banner-error" role="alert">
          {err} {stale && <button type="button" className="btn btn-secondary" onClick={() => window.location.reload()}>{t('detail.reload')}</button>}
        </div>
      )}
      <div className="form-actions">
        <button type="submit" className="btn btn-primary" disabled={confirm.isPending}><CircleCheck aria-hidden="true" size={16} />{t('detail.confirmSubmit')}</button>
      </div>
    </form>
  )
}

export default function DocumentDetailPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const q = useDocument(id)
  const [tab, setTab] = useState<Tab>('details')
  const [adding, setAdding] = useState(false)

  if (q.isPending) return <p role="status">{t('common.loading')}</p>
  if (q.isError) {
    if (q.error instanceof ApiError && (q.error.status === 404 || q.error.status === 403)) return <NotFoundPage />
    return <div className="banner banner-error" role="alert">{t('common.error')} <button type="button" className="btn btn-secondary" onClick={() => void q.refetch()}>{t('common.retry')}</button></div>
  }
  const d = q.data
  const th = i18n.language === 'th'
  const latest = d.versions.reduce<VersionDto | undefined>((m, v) => (!m || v.number > m.number ? v : m), undefined)
  const file = latest?.files.find((f) => f.role === 'BasePdf') ?? latest?.files[0]
  const paper = d.signatureMethod === 'Physical' || d.signatureMethod === 'AlreadySigned' || (d.status === 'Draft' && !d.permissions.canConfirm)
  const electronic = d.signatureMethod === 'Electronic' && d.status !== 'Draft' && d.status !== 'Registered'
  // The creator of a draft whose type allows e-signing may also suggest electronic signers (the admin decides at confirmation).
  const suggest = d.status === 'Draft' && d.typeElectronicSigningEligible && !d.permissions.canConfirm && d.signatureMethod !== 'AlreadySigned'
  const finals = latest?.files.filter((f) => f.role === 'FinalPdf') ?? []
  const signedPdf = d.status === 'Completed' ? finals[finals.length - 1] : undefined

  return (
    <>
      <nav className="focusbar" aria-label={t('form.breadcrumb')}>
        <Link to="/register">{t('nav.register')}</Link>
        <ChevronRight aria-hidden="true" size={14} />
        <span aria-current="page" className="num">{d.reference}</span>
      </nav>

      <header className="doc-head">
        <div className="row-meta">
          <StatusChip status={d.status} />
          <TypeChip label={th ? d.typeNameTh : d.typeNameEn} />
          <span className="chip chip-type">{t(`classification.${d.classification}`)}</span>
          {d.provenance === 'Imported' && <span className="chip chip-type">{t('provenance.Imported')}</span>}
        </div>
        <h1 className="wrap-any">{d.title}</h1>
        <p className="muted">{d.reference} · {th ? d.departmentNameTh : d.departmentNameEn}</p>
        <div className="doc-actions">
          {file && <a className="btn btn-secondary" href={fileUrl(d.id, file.id, 'attachment')} download><Download aria-hidden="true" size={16} />{t(signedPdf ? 'detail.downloadOriginal' : 'detail.download')}</a>}
          {d.permissions.canAddVersion && (
            <button type="button" className="btn btn-secondary" aria-expanded={adding} onClick={() => setAdding((v) => !v)}><FilePlus2 aria-hidden="true" size={16} />{t('detail.addVersion')}</button>
          )}
        </div>
      </header>

      {d.permissions.canConfirm && d.status === 'Draft' && <ConfirmPanel d={d} />}
      {paper && <PaperPanel d={d} />}
      {electronic && <RoutePanel d={d} />}
      {suggest && <details className="suggest-route"><summary>{t('route.suggest')}</summary><RoutePanel d={d} /></details>}
      {adding && d.permissions.canAddVersion && <AddVersionPanel d={d} />}

      <div className="doc-body">
        <section className="preview" aria-label={t('detail.preview')}>
          {signedPdf && <p className="muted">{t('detail.previewSigned')}</p>}
          {file ? (
            <object type="application/pdf" data={fileUrl(d.id, (signedPdf ?? file).id, 'inline')} aria-label={t('detail.previewOf', { title: d.title })}>
              <div className="preview-fallback">
                <p>{t('detail.previewFallback')}</p>
                <a className="btn btn-primary" href={fileUrl(d.id, file.id, 'attachment')} download>{t('detail.download')}</a>
              </div>
            </object>
          ) : <p className="muted">{t('detail.noFile')}</p>}
          {latest && <p className="muted">{t('detail.versionN', { n: latest.number })} · {t('detail.manifest')}: <code title={latest.manifestSha256 ?? undefined}>{shortHash(latest.manifestSha256)}</code></p>}
        </section>

        <section className="side" aria-label={t('detail.panel')}>
          <Tabs idPrefix="doc" label={t('detail.panel')} selected={tab} onSelect={setTab}
            tabs={[
              { id: 'details', label: t('detail.tabs.details') },
              { id: 'activity', label: t('detail.tabs.activity') },
              { id: 'versions', label: t('detail.tabs.versions'), count: d.versions.length },
              { id: 'access', label: t('detail.tabs.access') },
            ]} />
          <div role="tabpanel" id="doc-panel" aria-labelledby={`doc-tab-${tab}`} className="panel tabpanel">
            {tab === 'details' && <DetailsTab d={d} />}
            {tab === 'activity' && <ActivityTab id={d.id} />}
            {tab === 'versions' && <VersionsTab d={d} />}
            {tab === 'access' && <AccessPanel documentId={d.id} permissions={d.permissions} />}
          </div>
        </section>
      </div>
    </>
  )
}
