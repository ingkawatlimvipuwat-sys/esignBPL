import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useDeleteStoredSignature, useSaveStoredSignature, useStoredSignature } from '../api/signing'
import type { Strokes } from '../api/types'
import { SignaturePad, SignaturePreview } from '../components/SignaturePad'
import type { Me } from '../api/types'
import { DevUserSwitcher } from '../components/DevUserSwitcher'
import { LanguageToggle } from '../components/LanguageToggle'
import { useSignOut } from '../components/useSignOut'
import { useUserSwitched } from '../components/useUserSwitched'

/** Account > Signature (D-002): draw once, reuse. Using it still needs the intent tick and identity confirmation each time. */
function SavedSignature() {
  const { t } = useTranslation()
  const q = useStoredSignature()
  const save = useSaveStoredSignature(), remove = useDeleteStoredSignature()
  const [editing, setEditing] = useState(false)
  const [drawn, setDrawn] = useState<Strokes | null>(null)
  const has = q.data?.hasSignature && q.data.strokes
  return (
    <section className="account-card" aria-labelledby="acc-sig-h">
      <h2 id="acc-sig-h">{t('signature.title')}</h2>
      <p className="muted">{t('signature.help')}</p>
      {q.isPending ? <p role="status">{t('common.loading')}</p> : editing ? (
        <>
          <SignaturePad label={t('sign.padLabel')} onChange={setDrawn} />
          {save.isError && <div className="banner banner-error" role="alert">{t('common.error')}</div>}
          <div className="form-actions">
            <button type="button" className="btn btn-secondary" onClick={() => { setEditing(false); setDrawn(null) }}>{t('common.cancel')}</button>
            <button type="button" className="btn btn-primary" disabled={!drawn || save.isPending} onClick={() => drawn && save.mutate(drawn, { onSuccess: () => { setEditing(false); setDrawn(null) } })}>{t('signature.save')}</button>
          </div>
        </>
      ) : (
        <>
          {has ? <SignaturePreview strokes={q.data!.strokes!} label={t('sign.savedPreview')} /> : <p>{t('signature.none')}</p>}
          <div className="form-actions">
            <button type="button" className="btn btn-secondary" onClick={() => setEditing(true)}>{t(has ? 'signature.replace' : 'signature.draw')}</button>
            {has && <button type="button" className="btn btn-secondary" disabled={remove.isPending} onClick={() => remove.mutate()}>{t('signature.remove')}</button>}
          </div>
        </>
      )}
    </section>
  )
}

export default function AccountPage({ me }: { me: Me }) {
  const { t } = useTranslation()
  const switched = useUserSwitched()
  const signOut = useSignOut()
  return (
    <>
      <header className="page-head"><h1>{t('account.title')}</h1><p>{t('account.subtitle')}</p></header>
      <section className="account-card" aria-label={t('account.title')}>
        <div><span className="muted">{t('account.name')}</span><div className="account-name">{me.displayName}</div></div>
        <div>
          <span className="muted">{t('account.capabilities')}</span>
          {me.capabilities.length === 0 && me.adminDepartmentIds.length === 0
            ? <div>{t('account.none')}</div>
            : (
              <ul className="account-list">
                {me.capabilities.map((c) => <li key={c}>{t(`capability.${c}`, { defaultValue: c })}</li>)}
                {me.adminDepartmentIds.length > 0 && <li>{t('account.adminDepartments', { count: me.adminDepartmentIds.length })}</li>}
              </ul>
            )}
        </div>
        <div><span className="muted" id="acc-lang">{t('account.language')}</span><LanguageToggle /></div>
        <div><button type="button" className="btn btn-secondary" onClick={() => void signOut()}>{t('auth.signOut')}</button></div>
        {import.meta.env.DEV && <DevUserSwitcher currentUserId={me.id} onSwitched={switched} />}
      </section>
      <SavedSignature />
    </>
  )
}
