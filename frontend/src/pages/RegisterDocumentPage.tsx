import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { FileText, Info } from 'lucide-react'
import { ApiError, newIdempotencyKey } from '../api/client'
import { useLookups, useMe, useRegisterDocument } from '../api/hooks'
import type { Classification, RegisterDocumentRequest, SignatureMethod } from '../api/types'

/** Mirrors the server limit (Uploads:MaxBytes, 25 MB by default); the server enforces it regardless. */
export const MAX_UPLOAD_MB = Number(import.meta.env.VITE_MAX_UPLOAD_MB) || 25
export const MAX_UPLOAD_BYTES = MAX_UPLOAD_MB * 1024 * 1024
const CLASSIFICATIONS: Classification[] = ['GeneralInternal', 'DepartmentRestricted', 'Confidential', 'HighlyRestricted']
const REASONS = ['not_pdf', 'active_content', 'malware', 'too_large', 'encrypted', 'malformed']
type Method = Extract<SignatureMethod, 'None' | 'AlreadySigned'>

interface FormState {
  file: File | null; title: string; departmentId: string; typeId: string
  documentDate: string; dateUnknown: boolean; dueDate: string
  classification: Classification | ''; method: Method; description: string; tags: string
  // Already signed (import): what is known; unknown must be ticked, never guessed (I5).
  signingDate: string; signingDateUnknown: boolean; signers: string; signersUnknown: boolean; custodian: string; location: string
}
const EMPTY: FormState = {
  file: null, title: '', departmentId: '', typeId: '', documentDate: '', dateUnknown: false, dueDate: '',
  classification: '', method: 'None', description: '', tags: '',
  signingDate: '', signingDateUnknown: false, signers: '', signersUnknown: false, custodian: '', location: '',
}
const signerNames = (text: string) => text.split('\n').map((x) => x.trim()).filter(Boolean)

/** Error code (from client checks or the API) per form field. */
type Errors = Partial<Record<'file' | 'title' | 'departmentId' | 'typeId' | 'documentDate' | 'dueDate' | 'classification' | 'description' | 'tags' | 'form'
  | 'importDate' | 'importSigners' | 'importCustodian' | 'importLocation', string>>
const IMPORT_FIELDS: Record<string, keyof Errors> = {
  'importFacts.signingDate': 'importDate', 'importFacts.statedSignatories': 'importSigners', 'importFacts.custodian': 'importCustodian', 'importFacts.location': 'importLocation',
}

function validate(f: FormState): Errors {
  const e: Errors = {}
  if (!f.file) e.file = 'required'
  else if (f.file.size > MAX_UPLOAD_BYTES) e.file = 'too_large'
  else if (f.file.type !== 'application/pdf' && !f.file.name.toLowerCase().endsWith('.pdf')) e.file = 'not_pdf'
  if (!f.title.trim()) e.title = 'required'
  if (!f.departmentId) e.departmentId = 'required'
  if (!f.typeId) e.typeId = 'required'
  if (!f.documentDate && !f.dateUnknown) e.documentDate = 'required_or_unknown'
  if (!f.classification) e.classification = 'required'
  if (f.method === 'AlreadySigned') {
    if (!f.signingDate === !f.signingDateUnknown) e.importDate = 'date_or_unknown'
    if ((signerNames(f.signers).length > 0) === f.signersUnknown) e.importSigners = 'names_or_unknown'
    if (!f.custodian.trim()) e.importCustodian = 'required'
    if (!f.location.trim()) e.importLocation = 'required'
  }
  return e
}

function Field({ id, label, error, hint, optional, children }: { id: string; label: string; error?: string; hint?: string; optional?: boolean; children: ReactNode }) {
  const { t } = useTranslation()
  return (
    <div className="field">
      <label htmlFor={id}>{label}{optional && <span className="muted"> ({t('form.optional')})</span>}</label>
      {children}
      {hint && <span id={`${id}-hint`} className="muted">{hint}</span>}
      {error && <span id={`${id}-err`} className="field-error">{error}</span>}
    </div>
  )
}

export function RegisterDocumentPage() {
  const { t, i18n } = useTranslation()
  const th = i18n.language === 'th'
  const navigate = useNavigate()
  const me = useMe()
  const lookups = useLookups()
  const register = useRegisterDocument()
  const [f, setF] = useState<FormState>(EMPTY)
  const [submitted, setSubmitted] = useState(false)
  const [server, setServer] = useState<Errors>({})
  const keyRef = useRef<string>(newIdempotencyKey())   // one key per form session; reused on retry, never rotated
  const [existing, setExisting] = useState<{ id?: string; reference?: string } | null>(null)
  const summaryRef = useRef<HTMLDivElement>(null)
  const [summaryTick, setSummaryTick] = useState(0)

  const allowedDepts = useMemo(() => {
    const all = lookups.data?.departments ?? []
    if (me.data?.capabilities?.includes('RecordsAdministration')) return all
    const ids = new Set([...(me.data?.memberDepartmentIds ?? []), ...(me.data?.adminDepartmentIds ?? [])])
    return all.filter((d) => ids.has(d.id))
  }, [me.data, lookups.data])
  const recordsAdmin = !!me.data?.capabilities?.includes('RecordsAdministration')
  const departmentId = f.departmentId || (allowedDepts.length === 1 ? allowedDepts[0].id : '')
  const dept = allowedDepts.find((d) => d.id === departmentId)

  const update = (patch: Partial<FormState>) => { setF((s) => ({ ...s, ...patch })); setServer({}); setExisting(null) }
  const client = submitted ? validate({ ...f, departmentId }) : {}
  const codes: Errors = { ...client, ...server }
  /** Translate an error code; unknown codes fall back to a generic message. */
  const msg = (field: keyof Errors, code?: string) => {
    if (!code) return undefined
    if (field.startsWith('import')) return i18n.exists(`importErrors.${code}`) ? t(`importErrors.${code}`) : t('form.errors.invalid')
    const key = field === 'form' ? `form.errors.${code}` : `form.errors.${field}.${code}`
    return i18n.exists(key) ? t(key, { size: MAX_UPLOAD_MB }) : t('form.errors.invalid')
  }
  const err = (field: keyof Errors) => msg(field, codes[field])
  const aria = (field: keyof Errors, id: string, hint?: boolean) => ({
    'aria-invalid': codes[field] ? true : undefined,
    'aria-describedby': [hint ? `${id}-hint` : '', codes[field] ? `${id}-err` : ''].filter(Boolean).join(' ') || undefined,
  })

  function onSubmit(e: React.FormEvent) {
    e.preventDefault()
    setSubmitted(true)
    const v = validate({ ...f, departmentId })
    if (Object.keys(v).length) { setSummaryTick((n) => n + 1); return }
    const imported = f.method === 'AlreadySigned'
    const metadata: RegisterDocumentRequest = {
      title: f.title.trim(), description: f.description.trim() || undefined, departmentId, typeId: f.typeId,
      documentDate: f.dateUnknown ? null : f.documentDate, documentDateUnknown: f.dateUnknown, dueDate: f.dueDate || null,
      classification: f.classification as Classification, signatureMethod: f.method, provenance: imported ? 'Imported' : 'Registered',
      tags: f.tags.split(',').map((x) => x.trim()).filter(Boolean),
      importFacts: imported ? {
        signingDate: f.signingDateUnknown ? null : f.signingDate, signingDateUnknown: f.signingDateUnknown,
        statedSignatories: f.signersUnknown ? [] : signerNames(f.signers), signatoriesUnknown: f.signersUnknown,
        custodian: f.custodian.trim(), location: f.location.trim(),
      } : undefined,
    }
    register.mutate({ metadata, file: f.file!, idempotencyKey: keyRef.current }, {
      onSuccess: (created) => navigate(`/documents/${created.id}`),
      onError: (error) => {
        const next: Errors = {}
        if (error instanceof ApiError) {
          if (error.status === 413) next.file = 'too_large'
          else if (error.status === 503) next.form = 'scanner_unavailable'
          else if (error.status === 422 && error.type === 'upload_rejected') {
            const reason = (error.body as { reason?: string } | null)?.reason
            next.file = reason && REASONS.includes(reason) ? reason : 'rejected'
          } else if (error.status === 422 && error.type === 'validation_error') {
            for (const [field, list] of Object.entries(error.fieldErrors)) {
              const key = (IMPORT_FIELDS[field] ?? (field === 'documentDateUnknown' ? 'documentDate' : field === 'metadata' ? 'form' : field)) as keyof Errors
              next[key in EMPTY || key === 'form' || key.startsWith('import') ? key : 'form'] = list[0]
            }
          } else if (error.status === 403) next.form = 'forbidden'
          else if (error.type === 'idempotency_key_reused') {
            // The key already registered a document with different content: keep the key and point at that document.
            const b = error.body as { id?: string; reference?: string } | null
            setExisting({ id: b?.id, reference: b?.reference })
          }
          else next.form = 'generic'
        } else next.form = 'generic'
        setServer(next)
        setSummaryTick((n) => n + 1)
      },
    })
  }

  useEffect(() => { if (summaryTick) summaryRef.current?.focus() }, [summaryTick])
  const fieldIds: Record<string, string> = {
    file: 'rd-file', title: 'rd-title', departmentId: 'rd-dept', typeId: 'rd-type', documentDate: 'rd-date', dueDate: 'rd-due',
    classification: 'rd-class-GeneralInternal', description: 'rd-desc', tags: 'rd-tags',
  }
  const summary = (Object.keys(codes) as (keyof Errors)[]).filter((k) => codes[k]).map((k) => ({ field: k, text: msg(k, codes[k]) ?? '' }))
  const showSummary = summary.length > 0 || existing !== null
  const focusField = (id: string) => (e: React.MouseEvent) => { e.preventDefault(); document.getElementById(id)?.focus() }
  const fileId = 'rd-file'
  return (
    <>
      <nav aria-label={t('form.breadcrumb')} className="muted"><Link to="/register">{t('nav.register')}</Link> / <span>{t('actions.registerDocument')}</span></nav>
      <header className="page-head">
        <h1>{t('actions.registerDocument')}</h1>
        <p>{t('form.subtitle')}</p>
      </header>
      <form className="form" onSubmit={onSubmit} noValidate aria-busy={register.isPending}>
        <div ref={summaryRef} tabIndex={-1} role="alert" className={showSummary ? 'banner banner-error error-summary' : 'vh'} aria-live="assertive">
          {showSummary && (
            <>
              <strong>{t('form.errors.summary')}</strong>
              <ul>
                {existing && (
                  <li>
                    {existing.reference ? t('form.errors.alreadyRegistered', { reference: existing.reference }) : t('form.errors.alreadyRegisteredNoId')}{' '}
                    <Link to={existing.id ? `/documents/${existing.id}` : '/requests'}>{t(existing.id ? 'form.errors.openIt' : 'form.errors.myRequests')}</Link>
                  </li>
                )}
                {summary.map((i) => (
                  <li key={i.field}>
                    {i.field === 'form' ? i.text : <a href={`#${fieldIds[i.field]}`} onClick={focusField(fieldIds[i.field])}>{i.text}</a>}
                  </li>
                ))}
              </ul>
            </>
          )}
        </div>

        <fieldset className="card">
          <legend>{t('form.file.legend')}</legend>
          <Field id={fileId} label={t('form.file.label')} error={err('file')} hint={t('form.file.hint', { size: MAX_UPLOAD_MB })}>
            <input id={fileId} type="file" accept="application/pdf,.pdf" {...aria('file', fileId, true)}
              onChange={(e) => update({ file: e.target.files?.[0] ?? null })} />
          </Field>
          {f.file && <p className="muted"><FileText aria-hidden="true" size={16} /> {f.file.name} · {(f.file.size / 1024 / 1024).toFixed(2)} MB</p>}
          <p className="muted"><Info aria-hidden="true" size={16} /> {t('form.file.checks')}</p>
        </fieldset>

        <fieldset className="card">
          <legend>{t('form.details.legend')}</legend>
          <Field id="rd-title" label={t('form.details.title')} error={err('title')}>
            <input id="rd-title" value={f.title} maxLength={300} {...aria('title', 'rd-title')} onChange={(e) => update({ title: e.target.value })} />
          </Field>
          <Field id="rd-dept" label={t('form.details.department')} error={err('departmentId')}
            hint={recordsAdmin ? t('form.details.departmentAll') : me.data && allowedDepts.length === 0 && !lookups.isPending ? t('form.details.noDepartment') : undefined}>
            <select id="rd-dept" value={departmentId} {...aria('departmentId', 'rd-dept', recordsAdmin || allowedDepts.length === 0)} onChange={(e) => update({ departmentId: e.target.value })}>
              <option value="">{t('form.choose')}</option>
              {allowedDepts.map((d) => <option key={d.id} value={d.id}>{th ? d.nameTh : d.nameEn}</option>)}
            </select>
          </Field>
          <Field id="rd-type" label={t('form.details.type')} error={err('typeId')}>
            <select id="rd-type" value={f.typeId} {...aria('typeId', 'rd-type')} onChange={(e) => update({ typeId: e.target.value })}>
              <option value="">{t('form.choose')}</option>
              {(lookups.data?.types ?? []).map((x) => <option key={x.id} value={x.id}>{th ? x.nameTh : x.nameEn}</option>)}
            </select>
          </Field>
          <Field id="rd-date" label={t('form.details.documentDate')} hint={t('form.details.documentDateHint')} error={err('documentDate')}>
            <input id="rd-date" type="date" value={f.documentDate} disabled={f.dateUnknown} {...aria('documentDate', 'rd-date', true)}
              onChange={(e) => update({ documentDate: e.target.value })} />
          </Field>
          <label className="check">
            <input type="checkbox" checked={f.dateUnknown} aria-describedby={codes.documentDate ? 'rd-date-err' : undefined} onChange={(e) => update({ dateUnknown: e.target.checked, documentDate: e.target.checked ? '' : f.documentDate })} />
            <span>{t('form.details.dateUnknown')}</span>
          </label>
          <Field id="rd-due" label={t('form.details.dueDate')} optional error={err('dueDate')}>
            <input id="rd-due" type="date" value={f.dueDate} {...aria('dueDate', 'rd-due')} onChange={(e) => update({ dueDate: e.target.value })} />
          </Field>
          <fieldset className="radios" aria-describedby={['rd-class-note', err('classification') ? 'rd-class-err' : ''].filter(Boolean).join(' ')}>
            <legend>{t('form.details.classification')}</legend>
            {CLASSIFICATIONS.map((c) => (
              <label key={c} className="check">
                <input id={`rd-class-${c}`} type="radio" name="classification" value={c} checked={f.classification === c} aria-invalid={codes.classification ? true : undefined}
                  onChange={() => update({ classification: c })} />
                <span>{t(`classification.${c}`)}</span>
              </label>
            ))}
            <p id="rd-class-note" className="muted">{t('form.details.classificationNote')}</p>
            {err('classification') && <span id="rd-class-err" className="field-error">{err('classification')}</span>}
          </fieldset>
          <Field id="rd-desc" label={t('form.details.description')} optional error={err('description')}>
            <textarea id="rd-desc" rows={3} maxLength={4000} value={f.description} {...aria('description', 'rd-desc')} onChange={(e) => update({ description: e.target.value })} />
          </Field>
          <Field id="rd-tags" label={t('form.details.tags')} optional hint={t('form.details.tagsHint')} error={err('tags')}>
            <input id="rd-tags" value={f.tags} {...aria('tags', 'rd-tags', true)} onChange={(e) => update({ tags: e.target.value })} />
          </Field>
        </fieldset>

        <fieldset className="card">
          <legend>{t('form.method.legend')}</legend>
          {(['None', 'AlreadySigned'] as Method[]).map((m) => (
            <label key={m} className="check">
              <input type="radio" name="method" value={m} checked={f.method === m} onChange={() => update({ method: m })} />
              <span><strong>{t(`form.method.${m}`)}</strong><br /><span className="muted">{t(`form.method.${m}Desc`)}</span></span>
            </label>
          ))}
          {f.method === 'AlreadySigned' && (
            <div className="import-facts">
              <h3>{t('form.import.legend')}</h3>
              <p className="muted">{t('form.import.help')}</p>
              <div className="field-row">
                <Field id="rd-sdate" label={t('form.import.signingDate')} error={err('importDate')}>
                  <input id="rd-sdate" type="date" value={f.signingDate} disabled={f.signingDateUnknown} {...aria('importDate', 'rd-sdate')}
                    onChange={(e) => update({ signingDate: e.target.value })} />
                </Field>
                <label className="check"><input type="checkbox" checked={f.signingDateUnknown} onChange={(e) => update({ signingDateUnknown: e.target.checked, signingDate: '' })} />
                  <span>{t('form.import.dateUnknown')}</span></label>
              </div>
              <Field id="rd-signers" label={t('form.import.signers')} error={err('importSigners')}>
                <textarea id="rd-signers" rows={3} value={f.signers} disabled={f.signersUnknown} {...aria('importSigners', 'rd-signers')}
                  onChange={(e) => update({ signers: e.target.value })} />
              </Field>
              <label className="check"><input type="checkbox" checked={f.signersUnknown} onChange={(e) => update({ signersUnknown: e.target.checked, signers: '' })} />
                <span>{t('form.import.signersUnknown')}</span></label>
              <div className="field-row">
                <Field id="rd-cust" label={t('form.import.custodian')} error={err('importCustodian')}>
                  <input id="rd-cust" maxLength={200} value={f.custodian} {...aria('importCustodian', 'rd-cust')} onChange={(e) => update({ custodian: e.target.value })} />
                </Field>
                <Field id="rd-loc" label={t('form.import.location')} error={err('importLocation')}>
                  <input id="rd-loc" maxLength={200} value={f.location} {...aria('importLocation', 'rd-loc')} onChange={(e) => update({ location: e.target.value })} />
                </Field>
              </div>
            </div>
          )}
          <p className="muted"><Info aria-hidden="true" size={16} /> {t('form.method.later')}</p>
        </fieldset>

        <fieldset className="card">
          <legend>{t('form.access.legend')}</legend>
          <p>{dept ? t('form.access.summaryDept', { dept: th ? dept.nameTh : dept.nameEn }) : t('form.access.summary')}</p>
          <p className="muted">{t('form.access.exclusionNote')}</p>
        </fieldset>

        <div className="form-actions">
          <p className="muted">{t('form.draftNote')}</p>
          <Link className="btn btn-secondary" to="/register">{t('common.cancel')}</Link>
          <button type="submit" className="btn btn-primary" disabled={register.isPending}>{register.isPending ? t('form.submitting') : t('form.submit')}</button>
        </div>
      </form>
    </>
  )
}

export default RegisterDocumentPage
