import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ChevronRight, CircleCheck, Undo2 } from 'lucide-react'
import { ApiError } from '../api/client'
import { useDocument, usePhysical, useVerify } from '../api/hooks'
import type { DocumentDetail, PhysicalView, VerificationOutcome } from '../api/types'
import { errorMessage } from '../lib/errors'
import NotFoundPage from './NotFoundPage'

const inline = (docId: string, fileId: string) => `/api/v1/documents/${docId}/files/${fileId}?disposition=inline`

function Preview({ title, url }: { title: string; url: string }) {
  return (
    <figure className="verify-preview">
      <figcaption>{title}</figcaption>
      <object type="application/pdf" data={url} aria-label={title}><a className="btn btn-secondary" href={url}>{title}</a></object>
    </figure>
  )
}

function VerifyForm({ d, p }: { d: DocumentDetail; p: PhysicalView }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const verify = useVerify(d.id)
  const latestScan = p.submissions.at(-1) ?? null
  const latestVersion = d.versions.reduce((m, v) => (v.number > m.number ? v : m), d.versions[0])
  const original = latestVersion.files.find((f) => f.role === 'BasePdf')
  const [checks, setChecks] = useState<Record<string, boolean>>(() => Object.fromEntries(p.checkKeys.map((k) => [k, false])))
  const [signers, setSigners] = useState(() => p.expectedSignatories.map((s) => ({ id: s.id, name: s.displayName, present: null as boolean | null, date: '' })))
  const [custodian, setCustodian] = useState(d.currentCustodian ?? p.importFacts?.custodian ?? '')
  const [location, setLocation] = useState(d.currentPaperLocation ?? p.importFacts?.location ?? '')
  const [reason, setReason] = useState('')

  const complete = p.checkKeys.every((k) => checks[k]) && signers.every((s) => s.present === true) && custodian.trim() !== '' && location.trim() !== ''
  function send(outcome: VerificationOutcome) {
    verify.mutate({
      submissionId: latestScan?.id ?? null, checks,
      signatories: signers.map((s) => ({ expectedSignatoryId: s.id, present: s.present === true, statedDate: s.date || null })),
      custodian: custodian.trim(), location: location.trim(), outcome, reason: outcome === 'Returned' ? reason.trim() : undefined, expectedVersion: d.concurrencyToken,
    }, { onSuccess: () => navigate(`/documents/${d.id}`) })
  }
  const submitVerified = (e: FormEvent) => { e.preventDefault(); if (complete) send('Verified') }
  const submitReturned = (e: FormEvent) => { e.preventDefault(); if (reason.trim()) send('Returned') }

  return (
    <>
      <div className="verify-previews">
        {original && <Preview title={t('verify.original')} url={inline(d.id, original.id)} />}
        {latestScan && <Preview title={t('verify.scan')} url={inline(d.id, latestScan.scanFileId)} />}
      </div>

      <form className="card inline-card" onSubmit={submitVerified} aria-labelledby="verify-checks-h">
        <h2 id="verify-checks-h">{t('verify.checks')}</h2>
        <fieldset className="radios"><legend className="vh">{t('verify.checks')}</legend>
          {p.checkKeys.map((k) => (
            <label key={k} className="check"><input type="checkbox" checked={checks[k] ?? false} onChange={(e) => setChecks((c) => ({ ...c, [k]: e.target.checked }))} />
              <span>{t(`verify.check.${k}`, { defaultValue: k })}</span></label>
          ))}
        </fieldset>

        {signers.length > 0 && (
          <>
            <h3>{t('verify.signers')}</h3>
            {signers.map((s, i) => (
              <fieldset key={s.id} className="signer-check">
                <legend>{s.name}</legend>
                <div className="chipgroup seg">
                  {([true, false] as const).map((v) => (
                    <label key={String(v)} className="check"><input type="radio" name={`present-${s.id}`} checked={s.present === v}
                      onChange={() => setSigners((all) => all.map((x, j) => (j === i ? { ...x, present: v } : x)))} />
                      <span>{t(v ? 'verify.present' : 'verify.missing')}</span></label>
                  ))}
                </div>
                {s.present === true && (
                  <div className="field"><label htmlFor={`date-${s.id}`}>{t('verify.statedDate')}</label>
                    <input id={`date-${s.id}`} type="date" value={s.date} onChange={(e) => setSigners((all) => all.map((x, j) => (j === i ? { ...x, date: e.target.value } : x)))} /></div>
                )}
              </fieldset>
            ))}
          </>
        )}

        <h3>{t('verify.paper')}</h3>
        <div className="field-row">
          <div className="field"><label htmlFor="v-custodian">{t('paper.custodian')}</label><input id="v-custodian" maxLength={200} value={custodian} onChange={(e) => setCustodian(e.target.value)} /></div>
          <div className="field"><label htmlFor="v-location">{t('paper.location')}</label><input id="v-location" maxLength={200} value={location} onChange={(e) => setLocation(e.target.value)} /></div>
        </div>

        {verify.isError && <div className="banner banner-error" role="alert">{errorMessage(t, verify.error, 'paper.errors')}</div>}
        <div className="form-actions">
          {!complete && <p className="muted">{t('verify.readyHint')}</p>}
          <button type="submit" className="btn btn-primary" disabled={!complete || verify.isPending}><CircleCheck aria-hidden="true" size={16} />{t('verify.markVerified')}</button>
        </div>
      </form>

      {latestScan && (
        <form className="card inline-card" onSubmit={submitReturned} aria-labelledby="verify-return-h">
          <h2 id="verify-return-h">{t('verify.returnTitle')}</h2>
          <p className="muted">{t('verify.returnHelp')}</p>
          <div className="field"><label htmlFor="v-reason">{t('verify.reason')}</label>
            <textarea id="v-reason" rows={3} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} /></div>
          <div className="form-actions">
            <button type="submit" className="btn btn-secondary" disabled={!reason.trim() || verify.isPending}><Undo2 aria-hidden="true" size={16} />{t('verify.returnSubmit')}</button>
          </div>
        </form>
      )}
    </>
  )
}

/** UI spec §4.6 (mockup 4A): one page, visual check only. Mark verified is enabled only when every item passes. */
export default function VerifyScanPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const doc = useDocument(id)
  const physical = usePhysical(id, doc.isSuccess)
  if (doc.isPending || (doc.isSuccess && physical.isPending)) return <p role="status">{t('common.loading')}</p>
  if (doc.isError && doc.error instanceof ApiError && (doc.error.status === 404 || doc.error.status === 403)) return <NotFoundPage />
  if (doc.isError || physical.isError) return <div className="banner banner-error" role="alert">{t('common.error')}</div>
  const d = doc.data, p = physical.data!

  return (
    <>
      <nav className="focusbar" aria-label={t('form.breadcrumb')}>
        <Link to={`/documents/${d.id}`}>{d.reference}</Link>
        <ChevronRight aria-hidden="true" size={14} />
        <span aria-current="page">{t('verify.title')}</span>
      </nav>
      <header className="page-head">
        <h1 className="wrap-any">{t('verify.title')}</h1>
        <p>{d.title}</p>
      </header>
      <div className="banner" role="note">{t('verify.notice')}</div>
      {p.canVerify
        ? <VerifyForm d={d} p={p} />
        : <p className="muted">{p.verifyBlockedReason === 'second_checker_required' ? t('paper.secondChecker') : t('verify.cannot')} <Link to={`/documents/${d.id}`}>{t('verify.back')}</Link></p>}
    </>
  )
}
