import { useState, type FormEvent, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useQueryClient } from '@tanstack/react-query'
import { Eye, ShieldCheck, Trash2, UserPlus } from 'lucide-react'
import { ApiError } from '../api/client'
import {
  keys, useAccess, useAddAccess, useDecideExclusionRequest, useEffectiveViewers, useExclusionRequests, useRequestExclusion, useRevokeAccess,
} from '../api/hooks'
import type { AccessAdded, AccessEffect, AccessEntryDto, ExclusionRequestDto, PermissionHints, PolicyItem, Principal } from '../api/types'
import { Dialog } from '../components/Dialog'
import { PrincipalPicker } from '../components/PrincipalPicker'
import { currentLang } from '../i18n'
import { formatDateTime } from '../i18n/format'
import { errorMessage } from '../lib/errors'

/** Entries as the API returns them; the author's display name may be absent in older payloads. */
type EntryView = Omit<AccessEntryDto, 'createdByDisplayName'> & { createdByDisplayName?: string }
export interface AccessViewLike {
  policy: PolicyItem[]; grants: EntryView[]; exclusions: EntryView[]; exclusionCount?: number; canManage: boolean
}

function Entry({ e, onRemove }: { e: EntryView; onRemove?: (e: EntryView) => void }) {
  const { t } = useTranslation()
  const [confirm, setConfirm] = useState(false)
  return (
    <li className="entry">
      <div className="entry-main">
        <span><strong>{e.displayName}</strong> <span className="muted">{t(`principal.${e.principalKind}`)}</span></span>
        {e.reason && <span className="muted">{t('access.reason', { reason: e.reason })}</span>}
        <span className="muted">{t('access.addedBy', { by: e.createdByDisplayName ?? e.createdBy, when: formatDateTime(e.createdAt, currentLang()) })}</span>
      </div>
      {onRemove && !confirm && (
        <button type="button" className="btn btn-secondary" onClick={() => setConfirm(true)} aria-label={t('access.removeNamed', { name: e.displayName })}>
          <Trash2 aria-hidden="true" size={16} />{t('access.remove')}
        </button>
      )}
      {onRemove && confirm && (
        <span className="chipgroup confirm" role="group" aria-label={t('access.removeConfirm', { name: e.displayName })}>
          <span>{t('access.removeConfirm', { name: e.displayName })}</span>
          <button type="button" className="btn btn-primary" onClick={() => onRemove(e)}>{t('access.removeYes')}</button>
          <button type="button" className="btn btn-secondary" onClick={() => setConfirm(false)}>{t('common.cancel')}</button>
        </span>
      )}
    </li>
  )
}

/** Presentation of the access overview; management controls arrive through `children` and `onRemove`. */
export function AccessPanelView({ view, onRemove, children }: { view: AccessViewLike; onRemove?: (e: EntryView) => void; children?: ReactNode }) {
  const { t, i18n } = useTranslation()
  const remove = view.canManage ? onRemove : undefined
  const excludedCount = view.exclusionCount ?? view.exclusions.length
  return (
    <section aria-labelledby="access-title" className="access">
      <h2 id="access-title">{t('access.title')}</h2>

      <h3>{t('access.byPolicy')}</h3>
      <ul className="plain">
        {view.policy.map((p) => {
          const key = `access.policy.${p.kind}`
          return (
            <li key={p.kind}>
              <ShieldCheck aria-hidden="true" size={16} />{' '}
              <strong>{t(`access.policyLabel.${p.kind}`, { defaultValue: p.label })}</strong>
              {p.kind !== 'creator' && p.kind !== 'md' ? <span className="num"> ({p.count})</span> : null}
              {i18n.exists(key) && <span className="muted"> · {t(key)}</span>}
            </li>
          )
        })}
      </ul>

      <h3>{t('access.sharedWith')}</h3>
      {view.grants.length === 0 ? <p className="muted">{t('access.noGrants')}</p>
        : <ul className="plain entries">{view.grants.map((g) => <Entry key={g.id} e={g} onRemove={remove} />)}</ul>}

      <h3>{t('access.excluded')}</h3>
      {view.exclusions.length > 0
        ? <ul className="plain entries">{view.exclusions.map((x) => <Entry key={x.id} e={x} onRemove={remove} />)}</ul>
        : <p className="muted">{excludedCount === 0 || view.canManage ? t('access.noExclusions') : t('access.excludedCount', { count: excludedCount })}</p>}
      {children}
    </section>
  )
}

// ---- management ------------------------------------------------------------------------------------------------

function AddForm({ documentId }: { documentId: string }) {
  const { t } = useTranslation()
  const add = useAddAccess(documentId)
  const [who, setWho] = useState<Principal | null>(null)
  const [effect, setEffect] = useState<AccessEffect>('Grant')
  const [reason, setReason] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [warnings, setWarnings] = useState<string[]>([])
  const needReason = effect === 'Exclude' && reason.trim() === ''

  // Stage 3: a person on the signing route cannot simply be excluded; the server answers `active_signatory`.
  const onRoute = add.error instanceof ApiError && add.error.type === 'active_signatory'
  function submit(e?: FormEvent, removeFromRoute = false) {
    e?.preventDefault()
    setSubmitted(true)
    if (!who || needReason) return
    add.mutate({ principalKind: who.kind, principalId: who.id, effect, reason: reason.trim() || undefined, ...(removeFromRoute ? { removeFromRoute: true } : {}) }, {
      onSuccess: (r: AccessAdded) => { setWarnings(r.warnings); setWho(null); setReason(''); setSubmitted(false) },
    })
  }
  const errText = add.isError ? errorMessage(t, add.error, 'access.errors') : null
  return (
    <form className="card inline-card" onSubmit={submit} noValidate aria-labelledby="add-access-h">
      <h3 id="add-access-h">{t('access.addTitle')}</h3>
      <PrincipalPicker label={t('access.person')} value={who} onChange={(p) => { setWho(p); setWarnings([]) }} />
      {submitted && !who && <p className="field-error" role="alert">{t('access.errors.pickRequired')}</p>}
      <fieldset className="radios">
        <legend>{t('access.effect')}</legend>
        {(['Grant', 'Exclude'] as const).map((v) => (
          <label key={v} className="check">
            <input type="radio" name="effect" checked={effect === v} onChange={() => setEffect(v)} />
            <span>{t(v === 'Grant' ? 'access.effectGrant' : 'access.effectExclude')}</span>
          </label>
        ))}
      </fieldset>
      <div className="field">
        <label htmlFor="access-reason">{effect === 'Exclude' ? t('access.reasonRequired') : t('access.reasonOptional')}</label>
        <textarea id="access-reason" rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)}
          aria-invalid={submitted && needReason ? true : undefined} aria-describedby={submitted && needReason ? 'access-reason-err' : undefined} />
        {submitted && needReason && <span id="access-reason-err" className="field-error">{t('access.errors.reasonRequired')}</span>}
      </div>
      {errText && (
        <div className="banner banner-error" role="alert">{errText}
          {onRoute && <> <button type="button" className="btn btn-secondary" disabled={add.isPending} onClick={() => submit(undefined, true)}>{t('access.removeAndExclude')}</button></>}
        </div>
      )}
      {warnings.includes('md_members_unaffected') && <div className="banner" role="status">{t('access.warnings.md_members_unaffected')}</div>}
      <div className="form-actions">
        <button type="submit" className="btn btn-primary" disabled={add.isPending}><UserPlus aria-hidden="true" size={16} />{t(effect === 'Grant' ? 'access.submitGrant' : 'access.submitExclude')}</button>
      </div>
    </form>
  )
}

function EffectiveViewersButton({ documentId }: { documentId: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const q = useEffectiveViewers(documentId, true)
  return (
    <>
      <button type="button" className="btn btn-secondary" onClick={() => setOpen(true)} aria-haspopup="dialog">
        <Eye aria-hidden="true" size={16} />{t('access.preview', { count: q.data?.count ?? '…' })}
      </button>
      {open && (
        <Dialog title={t('access.previewTitle')} onClose={() => setOpen(false)}>
          {q.isPending && <p role="status">{t('common.loading')}</p>}
          {q.isError && <div className="banner banner-error" role="alert">{t('common.error')}</div>}
          {q.data && (
            <>
              <p className="muted">{t('access.previewNote', { count: q.data.count })}</p>
              {q.data.truncated && <div className="banner" role="status">{t('access.previewTruncated', { shown: q.data.people.length })}</div>}
              <ul className="plain viewers">
                {q.data.people.map((v) => (
                  <li key={v.userId}><strong>{v.displayName}</strong><span className="muted">{t(`access.via.${v.via}`, { defaultValue: v.via })}</span></li>
                ))}
              </ul>
            </>
          )}
        </Dialog>
      )}
    </>
  )
}

function RequestRow({ r, canDecide, documentId }: { r: ExclusionRequestDto; canDecide: boolean; documentId: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const decide = useDecideExclusionRequest(documentId)
  const [declining, setDeclining] = useState(false)
  const [note, setNote] = useState('')
  const [noteErr, setNoteErr] = useState(false)
  const pending = r.status === 'Pending'
  const refresh = () => { void qc.invalidateQueries({ queryKey: keys.exclusionRequests(documentId) }); void qc.invalidateQueries({ queryKey: keys.access(documentId) }) }
  const run = (apply: boolean) => decide.mutate({ requestId: r.id, apply, note: note.trim() }, {
    onError: (e) => { if (e instanceof ApiError && e.type === 'target_no_longer_eligible') refresh() },
  })
  return (
    <li className="entry">
      <div className="entry-main">
        <span><strong>{r.targetDisplayName}</strong> <span className="chip chip-type">{t(`access.requestStatus.${r.status}`)}</span></span>
        <span className="muted">{t('access.reason', { reason: r.reason })}</span>
        <span className="muted">{t('access.requestedBy', { by: r.requestedByDisplayName, when: formatDateTime(r.requestedAt, currentLang()) })}</span>
        {r.decisionNote && <span className="muted">{t('access.decisionNote', { note: r.decisionNote })}</span>}
        {decide.isError && <span className="field-error" role="alert">{errorMessage(t, decide.error, 'access.errors')}</span>}
        {declining && (
          <span className="field">
            <label htmlFor={`note-${r.id}`}>{t('access.declineNote')}</label>
            <textarea id={`note-${r.id}`} rows={2} maxLength={500} value={note} onChange={(e) => { setNote(e.target.value); setNoteErr(false) }}
              aria-invalid={noteErr ? true : undefined} />
            {noteErr && <span className="field-error">{t('access.errors.noteRequired')}</span>}
          </span>
        )}
      </div>
      {canDecide && pending && (
        <span className="chipgroup confirm">
          {!declining && <button type="button" className="btn btn-primary" disabled={decide.isPending} onClick={() => run(true)}>{t('access.apply')}</button>}
          {!declining && <button type="button" className="btn btn-secondary" onClick={() => setDeclining(true)}>{t('access.decline')}</button>}
          {declining && <button type="button" className="btn btn-primary" disabled={decide.isPending}
            onClick={() => { if (!note.trim()) { setNoteErr(true); return } run(false) }}>{t('access.declineConfirm')}</button>}
          {declining && <button type="button" className="btn btn-secondary" onClick={() => { setDeclining(false); setNoteErr(false) }}>{t('common.cancel')}</button>}
        </span>
      )}
    </li>
  )
}

function RequestForm({ documentId }: { documentId: string }) {
  const { t } = useTranslation()
  const req = useRequestExclusion(documentId)
  const [target, setTarget] = useState<Principal | null>(null)
  const [reason, setReason] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [sent, setSent] = useState(false)
  function submit(e: FormEvent) {
    e.preventDefault()
    setSubmitted(true)
    if (!target || !reason.trim()) return
    req.mutate({ targetUserId: target.id, reason: reason.trim() }, { onSuccess: () => { setTarget(null); setReason(''); setSubmitted(false); setSent(true) } })
  }
  return (
    <form className="card inline-card" onSubmit={submit} noValidate aria-labelledby="req-h">
      <h3 id="req-h">{t('access.requestTitle')}</h3>
      <p className="muted">{t('access.requestHelp')}</p>
      <PrincipalPicker label={t('access.requestTarget')} kinds={['User']} value={target} onChange={(p) => { setTarget(p); setSent(false) }} />
      {submitted && !target && <p className="field-error" role="alert">{t('access.errors.pickRequired')}</p>}
      <div className="field">
        <label htmlFor="req-reason">{t('access.reasonRequired')}</label>
        <textarea id="req-reason" rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)}
          aria-invalid={submitted && !reason.trim() ? true : undefined} />
        {submitted && !reason.trim() && <span className="field-error">{t('access.errors.reasonRequired')}</span>}
      </div>
      {req.isError && <div className="banner banner-error" role="alert">{errorMessage(t, req.error, 'access.errors')}</div>}
      {sent && <div className="banner" role="status">{t('access.requestSent')}</div>}
      <div className="form-actions"><button type="submit" className="btn btn-secondary" disabled={req.isPending}>{t('access.requestSubmit')}</button></div>
    </form>
  )
}

/** Access tab: overview, manager controls, and the exclusion-request flow. */
export function AccessPanel({ documentId, permissions }: { documentId: string; permissions: PermissionHints }) {
  const { t } = useTranslation()
  const access = useAccess(documentId)
  const revoke = useRevokeAccess(documentId)
  const manager = !!access.data?.canManage
  const requests = useExclusionRequests(documentId, manager || permissions.canRequestExclusion)

  if (access.isPending) return <p role="status">{t('common.loading')}</p>
  if (access.isError) return <div className="banner banner-error" role="alert">{t('common.error')}</div>
  const list = requests.data ?? []
  return (
    <AccessPanelView view={access.data} onRemove={(e) => revoke.mutate(e.id)}>
      {revoke.isError && <div className="banner banner-error" role="alert">{errorMessage(t, revoke.error, 'access.errors')}</div>}
      {manager && (
        <div className="manage">
          <div><EffectiveViewersButton documentId={documentId} /></div>
          <AddForm documentId={documentId} />
        </div>
      )}
      {permissions.canRequestExclusion && <RequestForm documentId={documentId} />}
      {(manager || permissions.canRequestExclusion) && (
        <>
          <h3>{manager ? t('access.requestsManage') : t('access.requestsMine')}</h3>
          {requests.isPending ? <p role="status">{t('common.loading')}</p>
            : requests.isError ? <div className="banner banner-error" role="alert">{t('access.requestsFailed')}</div>
            : list.length === 0 ? <p className="muted">{t('access.noRequests')}</p>
              : <ul className="plain entries">{list.map((r) => <RequestRow key={r.id} r={r} canDecide={manager} documentId={documentId} />)}</ul>}
        </>
      )}
    </AccessPanelView>
  )
}
