import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAdminTypes, useUpdateType, type TypeBody } from '../../api/adminHooks'
import type { AdminDocumentType, Classification } from '../../api/types'
import { Switch } from '../../components/Switch'
import { errorMessage } from '../../lib/errors'

const CLASSIFICATIONS: Classification[] = ['GeneralInternal', 'DepartmentRestricted', 'Confidential', 'HighlyRestricted']
const bodyOf = (x: AdminDocumentType): TypeBody => ({
  nameEn: x.nameEn, nameTh: x.nameTh, electronicSigningEligible: x.electronicSigningEligible, storedSignatureAllowed: x.storedSignatureAllowed,
  defaultClassification: x.defaultClassification, isActive: x.isActive,
})

function TypeRow({ x, onError }: { x: AdminDocumentType; onError: (e: unknown) => void }) {
  const { t, i18n } = useTranslation()
  const update = useUpdateType()
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState<TypeBody>(bodyOf(x))
  const save = (body: TypeBody, after?: () => void) => update.mutate({ id: x.id, body }, { onSuccess: after, onError })
  const name = i18n.language === 'th' ? x.nameTh : x.nameEn
  const toggle = (patch: Partial<TypeBody>) => save({ ...bodyOf(x), ...patch })
  return (
    <>
      <tr>
        <td><strong>{name}</strong><div className="muted num">{x.key}</div></td>
        <td><Switch pending={update.isPending} checked={x.electronicSigningEligible} onChange={(v) => toggle({ electronicSigningEligible: v })} label={t('admin.types.esignFor', { name })} hint={t('admin.types.fromStage3')} /></td>
        <td><Switch pending={update.isPending} checked={x.storedSignatureAllowed} onChange={(v) => toggle({ storedSignatureAllowed: v })} label={t('admin.types.storedFor', { name })} hint={t('admin.types.fromStage3')} /></td>
        <td>{t(`classification.${x.defaultClassification}`)}</td>
        <td><Switch pending={update.isPending} checked={x.isActive} onChange={(v) => toggle({ isActive: v })} label={t('admin.types.activeFor', { name })} hint={x.isActive ? t('admin.active') : t('admin.inactive')} /></td>
        <td><button type="button" className="btn btn-secondary" aria-expanded={editing} onClick={() => { setDraft(bodyOf(x)); setEditing((v) => !v) }}>{t('admin.edit')}</button></td>
      </tr>
      {editing && (
        <tr className="edit-row"><td colSpan={6}>
          <form className="inline-form" onSubmit={(e) => { e.preventDefault(); save(draft, () => setEditing(false)) }}>
            <div className="field"><label htmlFor={`tn-en-${x.id}`}>{t('admin.nameEn')}</label>
              <input id={`tn-en-${x.id}`} value={draft.nameEn} maxLength={100} required onChange={(e) => setDraft({ ...draft, nameEn: e.target.value })} /></div>
            <div className="field"><label htmlFor={`tn-th-${x.id}`}>{t('admin.nameTh')}</label>
              <input id={`tn-th-${x.id}`} value={draft.nameTh} maxLength={100} required onChange={(e) => setDraft({ ...draft, nameTh: e.target.value })} /></div>
            <div className="field"><label htmlFor={`tn-cl-${x.id}`}>{t('admin.types.defaultClassification')}</label>
              <select id={`tn-cl-${x.id}`} value={draft.defaultClassification} onChange={(e) => setDraft({ ...draft, defaultClassification: e.target.value as Classification })}>
                {CLASSIFICATIONS.map((c) => <option key={c} value={c}>{t(`classification.${c}`)}</option>)}
              </select></div>
            <button type="submit" className="btn btn-primary" disabled={update.isPending}>{t('admin.save')}</button>
            <button type="button" className="btn btn-secondary" onClick={() => setEditing(false)}>{t('common.cancel')}</button>
          </form>
        </td></tr>
      )}
    </>
  )
}

export function TypesSection() {
  const { t } = useTranslation()
  const q = useAdminTypes()
  const [err, setErr] = useState<unknown>(null)
  if (q.isPending) return <p role="status">{t('common.loading')}</p>
  if (q.isError) return <div className="banner banner-error" role="alert">{t('common.error')}</div>
  return (
    <section aria-labelledby="types-h">
      <h2 id="types-h">{t('admin.tabs.types')}</h2>
      <p className="muted">{t('admin.types.help')}</p>
      {err !== null && <div className="banner banner-error" role="alert">{errorMessage(t, err, 'admin.errors')}</div>}
      <div className="panel table-wrap">
        <table className="register-table">
          <thead><tr>
            <th scope="col">{t('admin.types.type')}</th><th scope="col">{t('admin.types.esign')}</th><th scope="col">{t('admin.types.stored')}</th>
            <th scope="col">{t('admin.types.defaultClassification')}</th><th scope="col">{t('admin.types.activeCol')}</th><th scope="col"><span className="vh">{t('admin.edit')}</span></th>
          </tr></thead>
          <tbody>{q.data.map((x) => <TypeRow key={x.id} x={x} onError={setErr} />)}</tbody>
        </table>
      </div>
    </section>
  )
}
