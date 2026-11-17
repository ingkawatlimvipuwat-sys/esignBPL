import { useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { CircleCheck, FileSearch, Printer, Upload, X } from 'lucide-react'
import { ApiError, newIdempotencyKey } from '../api/client'
import { useAddSigner, usePhysical, useRecordCustody, useRemoveSigner, useSigners, useSubmitScan } from '../api/hooks'
import type { DocumentDetail, PhysicalView, Principal } from '../api/types'
import { PrincipalPicker } from '../components/PrincipalPicker'
import { currentLang } from '../i18n'
import { formatDate, formatDateTime } from '../i18n/format'
import { errorMessage } from '../lib/errors'

const fileUrl = (docId: string, fileId: string) => `/api/v1/documents/${docId}/files/${fileId}?disposition=attachment`

/** Who needs to sign. Used on the document page and inside the confirm panel; the server decides who may edit. */
export function SignersEditor({ docId, canEdit, help }: { docId: string; canEdit: boolean; help?: string }) {
  const { t } = useTranslation()
  const signers = useSigners(docId)
  const add = useAddSigner(docId)
  const remove = useRemoveSigner(docId)
  const [mode, setMode] = useState<'person' | 'outsider'>('person')
  const [person, setPerson] = useState<Principal | null>(null)
  const [name, setName] = useState('')
  const [org, setOrg] = useState('')
  const [open, setOpen] = useState(false)
  const err = add.error ?? remove.error
  // Keep the card short: the add form opens on request once someone is listed.
  const showForm = canEdit && (open || (signers.data?.length ?? 0) === 0)

  // Not a <form>: this editor is also shown inside the confirm form, and a form inside a form submits the outer one.
  function submit() {
    const body = mode === 'person' ? (person ? { userId: person.id } : null) : (name.trim() ? { externalName: name.trim(), externalOrganisation: org.trim() || undefined } : null)
    if (!body) return
    add.mutate(body, { onSuccess: () => { setPerson(null); setName(''); setOrg('') } })
  }

  return (
    <div className="signers">
      <h3>{t('paper.signers')}</h3>
      {help && canEdit && <p className="muted">{help}</p>}
      {signers.isPending ? <p role="status">{t('common.loading')}</p> : signers.isError ? <p className="banner banner-error" role="alert">{t('common.error')}</p>
        : signers.data.length === 0 ? <p className="muted">{t('paper.noSigners')}</p> : (
          <ol className="signer-list">
            {signers.data.map((s) => (
              <li key={s.id}>
                <span><strong>{s.displayName}</strong>{s.kind === 'External' && <span className="muted"> · {s.externalOrganisation ?? t('paper.outsider')}</span>}{s.position && <span className="muted"> · {s.position}</span>}</span>
                {canEdit && (
                  <button type="button" className="btn btn-secondary picked-x" aria-label={t('paper.removeNamed', { name: s.displayName })} disabled={remove.isPending}
                    onClick={() => remove.mutate(s.id)}><X aria-hidden="true" size={16} /></button>
                )}
              </li>
            ))}
          </ol>
        )}
      {canEdit && !showForm && (
        <div><button type="button" className="btn btn-secondary" onClick={() => setOpen(true)}>{t('paper.addSigner')}</button></div>
      )}
      {showForm && (
        <div className="signer-add" role="group" aria-label={t('paper.add')}
          onKeyDown={(e) => { if (e.key === 'Enter' && e.target instanceof HTMLInputElement && e.target.type !== 'radio') { e.preventDefault(); submit() } }}>
          <div className="chipgroup seg" role="radiogroup" aria-label={t('paper.signers')}>
            {(['person', 'outsider'] as const).map((m) => (
              <label key={m} className="check"><input type="radio" name={`signer-mode-${docId}`} checked={mode === m} onChange={() => setMode(m)} />
                <span>{t(m === 'person' ? 'paper.addPerson' : 'paper.addOutsider')}</span></label>
            ))}
          </div>
          {mode === 'person'
            ? <PrincipalPicker label={t('paper.searchPerson')} kinds={['User']} value={person} onChange={setPerson} />
            : (
              <div className="field-row">
                <div className="field"><label htmlFor={`sg-name-${docId}`}>{t('paper.outsiderName')}</label>
                  <input id={`sg-name-${docId}`} value={name} maxLength={200} onChange={(e) => setName(e.target.value)} /></div>
                <div className="field"><label htmlFor={`sg-org-${docId}`}>{t('paper.outsiderOrg')}</label>
                  <input id={`sg-org-${docId}`} value={org} maxLength={200} onChange={(e) => setOrg(e.target.value)} /></div>
              </div>
            )}
          {err && <div className="banner banner-error" role="alert">{errorMessage(t, err, 'paper.errors')}</div>}
          <div className="form-actions">
            <button type="button" className="btn btn-secondary" disabled={add.isPending || (mode === 'person' ? !person : !name.trim())} onClick={submit}>{t('paper.add')}</button>
          </div>
        </div>
      )}
    </div>
  )
}

function Steps({ done }: { done: number }) {
  const { t } = useTranslation()
  const steps = ['signers', 'signed', 'checked'] as const
  return (
    <ol className="steps" aria-label={t('paper.stepLabel')}>
      {steps.map((s, i) => (
        <li key={s} data-done={i < done ? 'true' : undefined} aria-current={i === done ? 'step' : undefined}>
          {i < done && <CircleCheck aria-hidden="true" size={14} />}{t(`paper.steps.${s}`)}
        </li>
      ))}
    </ol>
  )
}

function UploadScan({ d, corrected }: { d: DocumentDetail; corrected?: boolean }) {
  const { t } = useTranslation()
  const submit = useSubmitScan(d.id)
  const input = useRef<HTMLInputElement>(null)
  const key = useRef(newIdempotencyKey())
  const [file, setFile] = useState<File | null>(null)
  function send(e: FormEvent) {
    e.preventDefault()
    if (!file) return
    submit.mutate({ file, expectedVersion: d.concurrencyToken, idempotencyKey: key.current }, { onSuccess: () => { key.current = newIdempotencyKey() } })
  }
  return (
    <form className="scan-upload" onSubmit={send}>
      <div className="field"><label htmlFor={`scan-${d.id}`}>{t('paper.chooseScan')}</label>
        <input ref={input} id={`scan-${d.id}`} type="file" accept="application/pdf,.pdf"
          onChange={(e) => { setFile(e.target.files?.[0] ?? null); key.current = newIdempotencyKey(); submit.reset() }} /></div>
      {submit.isError && <div className="banner banner-error" role="alert">{errorMessage(t, submit.error, 'paper.errors')}</div>}
      <div className="form-actions">
        <button type="submit" className="btn btn-primary" disabled={!file || submit.isPending}>
          <Upload aria-hidden="true" size={16} />{submit.isPending ? t('paper.uploading') : t(corrected ? 'paper.uploadCorrected' : 'paper.uploadScan')}
        </button>
      </div>
    </form>
  )
}

function Custody({ d, canChange }: { d: DocumentDetail; canChange: boolean }) {
  const { t } = useTranslation()
  const record = useRecordCustody(d.id)
  const [editing, setEditing] = useState(false)
  const [custodian, setCustodian] = useState(d.currentCustodian ?? '')
  const [location, setLocation] = useState(d.currentPaperLocation ?? '')
  if (!d.currentCustodian && !canChange) return null
  if (!editing) return (
    <p className="picked"><span className="muted">{t('paper.paperAt')}:</span>
      <strong>{d.currentCustodian ? t('paper.paperAtValue', { custodian: d.currentCustodian, location: d.currentPaperLocation }) : t('paper.unknown')}</strong>
      {canChange && <button type="button" className="btn btn-secondary" onClick={() => setEditing(true)}>{t('paper.changeLocation')}</button>}</p>
  )
  return (
    <form className="field-row" onSubmit={(e) => { e.preventDefault(); record.mutate({ custodian, location }, { onSuccess: () => setEditing(false) }) }}>
      <div className="field"><label htmlFor={`cu-${d.id}`}>{t('paper.custodian')}</label><input id={`cu-${d.id}`} required maxLength={200} value={custodian} onChange={(e) => setCustodian(e.target.value)} /></div>
      <div className="field"><label htmlFor={`lo-${d.id}`}>{t('paper.location')}</label><input id={`lo-${d.id}`} required maxLength={200} value={location} onChange={(e) => setLocation(e.target.value)} /></div>
      {record.isError && <div className="banner banner-error" role="alert">{errorMessage(t, record.error, 'paper.errors')}</div>}
      <div className="form-actions"><button type="button" className="btn btn-secondary" onClick={() => setEditing(false)}>{t('common.cancel')}</button>
        <button type="submit" className="btn btn-primary" disabled={record.isPending}>{t('paper.save')}</button></div>
    </form>
  )
}

function PaperRecord({ d, p }: { d: DocumentDetail; p: PhysicalView }) {
  const { t } = useTranslation()
  const lang = currentLang()
  if (p.submissions.length === 0 && p.verifications.length === 0 && !p.importFacts) return null
  return (
    <details className="paper-record">
      <summary>{t('paper.record')}</summary>
      {p.importFacts && (
        <dl className="kvs">
          <div className="kv"><dt>{t('paper.signingDate')}</dt><dd>{p.importFacts.signingDate ? formatDate(p.importFacts.signingDate, lang) : t('paper.unknown')}</dd></div>
          <div className="kv"><dt>{t('paper.signedBy')}</dt><dd>{p.importFacts.signatoriesUnknown ? t('paper.unknown') : p.importFacts.statedSignatories.join(', ')}</dd></div>
        </dl>
      )}
      {p.expectedSignatories.length > 0 && <p><span className="muted">{t('paper.signers')}:</span> {p.expectedSignatories.map((s) => s.displayName).join(', ')}</p>}
      <ul className="plain">
        {p.submissions.map((s, i) => (
          <li key={s.id}><a href={fileUrl(d.id, s.scanFileId)} download>{t('paper.scanN', { n: i + 1, v: s.versionNumber, name: s.submittedByDisplayName, when: formatDateTime(s.submittedAt, lang) })}</a></li>
        ))}
        {p.verifications.map((v) => (
          <li key={v.id}>{t('paper.checkRow', { outcome: t(`paper.outcome.${v.outcome}`), name: v.checkerDisplayName, when: formatDateTime(v.checkedAt, lang) })}
            {v.reason && <span className="muted"> — {v.reason}</span>}</li>
        ))}
      </ul>
      {p.submissions.length > 0 && <p className="muted">{t('paper.receivedNote')}</p>}
    </details>
  )
}

/** Paper signing for one document: progress, the single next step, and the record. Shown for Physical and imported documents. */
export function PaperPanel({ d }: { d: DocumentDetail }) {
  const { t } = useTranslation()
  const lang = currentLang()
  const q = usePhysical(d.id)
  if (q.isPending) return <p role="status">{t('common.loading')}</p>
  if (q.isError) return <div className="banner banner-error" role="alert">{q.error instanceof ApiError ? errorMessage(t, q.error, 'paper.errors') : t('common.error')}</div>
  const p = q.data
  const lastCheck = p.verifications.at(-1)
  const imported = d.signatureMethod === 'AlreadySigned'
  // A draft only shows the card to people who can list signers, or once someone has been listed.
  if (d.status === 'Draft' && (imported || (!p.canEditSignatories && p.expectedSignatories.length === 0))) return null
  const done = d.status === 'Completed' ? 3 : d.status === 'AwaitingVerification' ? 2 : d.status === 'Draft' ? 0 : 1

  return (
    <section className="card inline-card paper-panel" aria-labelledby="paper-h">
      <h2 id="paper-h">{t('paper.title')}</h2>
      {!imported && <Steps done={done} />}

      {d.status === 'AwaitingSignatures' && (
        <>
          <p>{t('paper.waitingSignatures')}</p>
          <div className="doc-actions"><Link className="btn btn-secondary" to={`/documents/${d.id}/cover-sheet`}><Printer aria-hidden="true" size={16} />{t('paper.printCover')}</Link></div>
          {p.canSubmit && <UploadScan d={d} />}
        </>
      )}
      {d.status === 'AwaitingVerification' && (
        p.canVerify
          ? <div className="doc-actions"><Link className="btn btn-primary" to={`/documents/${d.id}/verify`}><FileSearch aria-hidden="true" size={16} />{t('paper.checkNow')}</Link></div>
          : <p className="muted">{p.verifyBlockedReason === 'second_checker_required' ? t('paper.secondChecker') : t('paper.waitingCheck')}</p>
      )}
      {d.status === 'ReturnedForCorrection' && lastCheck && (
        <>
          <div className="banner" role="status">{t('paper.returned', { reason: lastCheck.reason ?? '' })}
            <br /><span className="muted">{t('paper.returnedBy', { name: lastCheck.checkerDisplayName, when: formatDateTime(lastCheck.checkedAt, lang) })}</span></div>
          {p.canSubmit && <UploadScan d={d} corrected />}
        </>
      )}
      {d.status === 'Completed' && d.verificationState === 'Verified' && lastCheck && (
        <p><CircleCheck aria-hidden="true" size={16} /> {t('paper.verified', { name: lastCheck.checkerDisplayName, when: formatDateTime(lastCheck.checkedAt, lang) })}
          {lastCheck.verifiedByUploader && <><br /><span className="muted">{t('paper.verifiedByUploader')}</span></>}</p>
      )}
      {d.status === 'Completed' && d.verificationState === 'NotVerified' && (
        <>
          <p>{t('paper.importedNotVerified')}</p>
          {p.canVerify && <div className="doc-actions"><Link className="btn btn-secondary" to={`/documents/${d.id}/verify`}>{t('paper.checkImport')}</Link></div>}
        </>
      )}

      {!imported && ['Draft', 'AwaitingSignatures', 'ReturnedForCorrection'].includes(d.status) && (
        <SignersEditor docId={d.id} canEdit={p.canEditSignatories} help={d.status === 'Draft' ? t('paper.signersHelpDraft') : t('paper.signersHelp')} />
      )}
      {d.status === 'Completed' && <Custody d={d} canChange={p.canRecordCustody} />}
      <PaperRecord d={d} p={p} />
    </section>
  )
}
