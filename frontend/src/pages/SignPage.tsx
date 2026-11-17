import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ChevronRight, CircleCheck, PenLine, ShieldCheck } from 'lucide-react'
import { ApiError, newIdempotencyKey } from '../api/client'
import { useDocument } from '../api/hooks'
import { devReauth, useIntentTexts, useRoute, useSign, useStoredSignature } from '../api/signing'
import type { SignedDto, Strokes } from '../api/types'
import { PdfPages } from '../components/PdfPages'
import { SignaturePad, SignaturePreview } from '../components/SignaturePad'
import { currentLang } from '../i18n'
import { formatDateTime } from '../i18n/format'
import { boxStyle } from './FieldPlacer'
import NotFoundPage from './NotFoundPage'
import { SignerOptions } from './RoutePanel'

type Step = 'read' | 'draw' | 'confirm' | 'done'
interface Pending { strokes: Strokes | null; useStored: boolean }
const draftKey = (id: string) => `bpl.sign.${id}`
const shortHash = (h: string | null) => (h ? `${h.slice(0, 8)}…${h.slice(-6)}` : '—')

/**
 * Signing flow (UI spec §4.3): read the whole document, draw or reuse a signature, confirm exactly what is being signed,
 * then wait for the server. One decision per screen. The screen never says "signed" before the server has answered.
 */
export default function SignPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const lang = currentLang()
  const navigate = useNavigate()
  const doc = useDocument(id)
  const route = useRoute(id)
  const stored = useStoredSignature()
  const intents = useIntentTexts()
  const sign = useSign(id)
  const resumed = useMemo<Pending | null>(() => {
    try { const raw = sessionStorage.getItem(draftKey(id)); sessionStorage.removeItem(draftKey(id)); return raw ? (JSON.parse(raw) as Pending) : null } catch { return null }
  }, [id])
  const [step, setStep] = useState<Step>(resumed ? 'confirm' : 'read')
  const [drawn, setDrawn] = useState<Strokes | null>(resumed?.strokes ?? null)
  const [useStored, setUseStored] = useState(resumed?.useStored ?? false)
  const [intent, setIntent] = useState(false)
  const [identity, setIdentity] = useState<'unknown' | 'confirmed' | 'needed'>('unknown')
  const [result, setResult] = useState<SignedDto | null>(null)
  const key = useRef(newIdempotencyKey())   // one key for this signing attempt: every retry repeats it, so it can only sign once
  // What the signer was shown when they started reading; the server refuses to sign anything else.
  const seen = useRef<{ assignmentId: string; versionId: string; revisionId: string; manifestSha256: string; stage: number; versionNumber: number } | null>(null)
  useEffect(() => { window.scrollTo?.(0, 0) }, [step])

  if (doc.isPending || route.isPending) return <p role="status">{t('common.loading')}</p>
  if (doc.isError || route.isError) return <NotFoundPage />
  const d = doc.data, r = route.data, cur = r.current
  const mine = r.myAssignment
  const myRow = cur?.stages.flatMap((s) => s.assignments.map((a) => ({ a, stage: s.order }))).find((x) => x.a.id === mine?.id)
  if (!seen.current && cur && mine?.canSign && myRow && cur.manifestSha256)
    seen.current = { assignmentId: mine.id, versionId: cur.versionId, revisionId: cur.id, manifestSha256: cur.manifestSha256, stage: myRow.stage, versionNumber: cur.versionNumber }
  const s = seen.current

  const crumb = (
    <nav className="focusbar" aria-label={t('form.breadcrumb')}>
      <Link to={`/documents/${id}`}>{d.reference}</Link><ChevronRight aria-hidden="true" size={14} /><span aria-current="page">{t('sign.title')}</span>
    </nav>
  )

  if (step === 'done' && result) {
    return (
      <>{crumb}
        <section className="card sign-card" aria-labelledby="sign-done-h">
          <h1 id="sign-done-h"><CircleCheck aria-hidden="true" size={22} /> {t('sign.doneTitle')}</h1>
          <p>{t('sign.doneBody', { when: formatDateTime(result.signedAt, lang) })}</p>
          {result.status === 'Finalising' && <p className="banner" role="status">{t('sign.finalising')}</p>}
          <p className="muted">{t('sign.recordId')}: <code>{shortHash(result.evidenceSha256)}</code></p>
          <div className="form-actions"><Link className="btn btn-primary" to={`/documents/${id}`}>{t('sign.backToDocument')}</Link><Link className="btn btn-secondary" to="/">{t('nav.actions')}</Link></div>
        </section>
      </>
    )
  }

  // While an attempt is unanswered or failed, stay on the confirm sheet: a lost connection may have signed on the server,
  // and the retry (same key) is what tells the person for certain.
  const attempting = sign.isPending || sign.isError
  if (!s || !cur || (!mine?.canSign && !attempting)) {
    const why = mine?.signBlockedReason
    return (
      <>{crumb}
        <section className="card sign-card"><h1>{t('sign.title')}</h1>
          <p className="banner" role="status">{t(why === 'not_released' ? 'route.notYourTurn' : why === 'already_signed' ? 'sign.alreadySigned' : 'sign.cannotSign')}</p>
          <div className="form-actions"><Link className="btn btn-primary" to={`/documents/${id}`}>{t('sign.backToDocument')}</Link></div>
        </section>
      </>
    )
  }

  const signature = useStored ? stored.data?.strokes ?? null : drawn
  const intentLanguage: 'en' | 'th' = i18n.language === 'th' ? 'th' : 'en'
  const err = sign.error
  const apiErr = err instanceof ApiError ? err : null
  const stale = apiErr?.type === 'stale_version'
  const network = !!err && !apiErr

  function send() {
    if (!s || !signature) return
    sign.mutate({ idempotencyKey: key.current, body: { assignmentId: s.assignmentId, versionId: s.versionId, revisionId: s.revisionId, manifestSha256: s.manifestSha256,
      ...(useStored ? {} : { strokes: signature }), useStored, intentConfirmed: intent, intentLanguage } }, {
      onSuccess: (res) => { setResult(res); setStep('done') },
      onError: (e) => { if (e instanceof ApiError && e.type === 'reauthentication_required') setIdentity('needed') },
    })
  }
  async function confirmIdentity() {
    if (import.meta.env.DEV) { await devReauth(); setIdentity('confirmed'); sign.reset(); return }
    // Production: the identity provider asks the person to sign in again, then returns here; keep the drawn signature for the return.
    try { sessionStorage.setItem(draftKey(id), JSON.stringify({ strokes: useStored ? null : drawn, useStored } satisfies Pending)) } catch { /* storage unavailable: the person draws again */ }
    window.location.assign(`/auth/reauth?returnUrl=${encodeURIComponent(`/documents/${id}/sign`)}`)
  }

  return (
    <>{crumb}
      <header className="page-head"><h1 className="wrap-any">{d.title}</h1>
        <p className="muted">{d.reference} · {t('detail.versionN', { n: s.versionNumber })} · {t('route.stageN', { n: s.stage })}</p></header>
      <ol className="steps" aria-label={t('sign.stepsLabel')}>
        {(['read', 'draw', 'confirm'] as const).map((x, i) => <li key={x} aria-current={step === x ? 'step' : undefined} data-done={['read', 'draw', 'confirm'].indexOf(step) > i ? 'true' : undefined}>{t(`sign.steps.${x}`)}</li>)}
      </ol>

      {step === 'read' && (
        <section aria-label={t('sign.steps.read')} className="sign-read">
          <p className="banner" role="status">{t('sign.readHelp')}</p>
          {cur.basePdfFileId && (
            <PdfPages url={`/api/v1/documents/${id}/files/${cur.basePdfFileId}?disposition=inline`} label={t('detail.previewOf', { title: d.title })}
              overlay={(n) => myRow?.a.field?.page === n ? <div className="spot spot-mine" style={boxStyle(myRow.a.field)}><span>{t('sign.yourSpot')}</span></div> : null} />
          )}
          <div className="sign-bar">
            <button type="button" className="btn btn-primary" onClick={() => setStep('draw')}><PenLine aria-hidden="true" size={16} />{t('sign.goSign')}</button>
          </div>
          <SignerOptions docId={id} route={r} onDone={() => navigate(`/documents/${id}`)} />
        </section>
      )}

      {step === 'draw' && (
        <section className="card sign-card" aria-labelledby="sign-draw-h">
          <h2 id="sign-draw-h">{t('sign.drawTitle')}</h2>
          {stored.data?.hasSignature && stored.data.strokes && (
            <fieldset className="radios"><legend className="vh">{t('sign.drawTitle')}</legend>
              <label className="check"><input type="radio" name="sig-source" checked={useStored} onChange={() => setUseStored(true)} /><span>{t('sign.useSaved')}</span></label>
              <label className="check"><input type="radio" name="sig-source" checked={!useStored} onChange={() => setUseStored(false)} /><span>{t('sign.drawNew')}</span></label>
            </fieldset>
          )}
          {useStored && stored.data?.strokes
            ? <SignaturePreview strokes={stored.data.strokes} label={t('sign.savedPreview')} />
            : <SignaturePad label={t('sign.padLabel')} onChange={setDrawn} />}
          <div className="form-actions">
            <button type="button" className="btn btn-secondary" onClick={() => setStep('read')}>{t('sign.back')}</button>
            <button type="button" className="btn btn-primary" disabled={!signature} onClick={() => { sign.reset(); setStep('confirm') }}>{t('sign.next')}</button>
          </div>
        </section>
      )}

      {step === 'confirm' && (
        <section className="card sign-card" aria-labelledby="sign-confirm-h">
          <h2 id="sign-confirm-h">{t('sign.confirmTitle')}</h2>
          <dl className="kvs">
            <div className="kv"><dt>{t('sign.document')}</dt><dd className="wrap-any">{d.reference} · {d.title}</dd></div>
            <div className="kv"><dt>{t('sign.version')}</dt><dd>{t('detail.versionN', { n: s.versionNumber })} · <code title={s.manifestSha256}>{shortHash(s.manifestSha256)}</code></dd></div>
            <div className="kv"><dt>{t('sign.yourPlace')}</dt><dd>{t('route.stageN', { n: s.stage })}</dd></div>
          </dl>
          {signature ? <SignaturePreview strokes={signature} label={t('sign.preview')} /> : <p className="banner banner-error" role="alert">{t('sign.noSignature')}</p>}
          <label className="check"><input type="checkbox" checked={intent} onChange={(e) => setIntent(e.target.checked)} />
            <span>{intents.data?.[intentLanguage] ?? t('sign.intent')}</span></label>
          <p className="muted"><ShieldCheck aria-hidden="true" size={16} /> {t('sign.identityNote')}</p>
          {identity !== 'confirmed' && (
            <div><button type="button" className={identity === 'needed' ? 'btn btn-primary' : 'btn btn-secondary'} onClick={() => void confirmIdentity()}>{t('sign.confirmIdentity')}</button></div>
          )}
          {identity === 'confirmed' && <p role="status"><CircleCheck aria-hidden="true" size={16} /> {t('sign.identityConfirmed')}</p>}

          {sign.isPending && <p className="banner" role="status">{t('sign.sending')}</p>}
          {network && <div className="banner banner-error" role="alert">{t('sign.notConfirmed')}</div>}
          {stale && <div className="banner banner-error" role="alert">{t('sign.stale')} <button type="button" className="btn btn-secondary" onClick={() => window.location.reload()}>{t('sign.openCurrent')}</button></div>}
          {apiErr && !stale && <div className="banner banner-error" role="alert">{t(`sign.errors.${apiErr.type}`, { defaultValue: t('sign.errors.other') })}</div>}

          <div className="form-actions">
            <button type="button" className="btn btn-secondary" disabled={sign.isPending} onClick={() => setStep('draw')}>{t('sign.back')}</button>
            <button type="button" className="btn btn-primary" disabled={!intent || !signature || sign.isPending || stale} onClick={send}>
              <PenLine aria-hidden="true" size={16} />{t(network ? 'sign.retry' : 'sign.sign')}</button>
          </div>
          <p className="muted note">{t('sign.notUntil')}</p>
        </section>
      )}
    </>
  )
}
