import { useTranslation } from 'react-i18next'
import type { Me } from '../api/types'
import { DevUserSwitcher } from '../components/DevUserSwitcher'
import { LanguageToggle } from '../components/LanguageToggle'
import { useSignOut } from '../components/useSignOut'
import { useUserSwitched } from '../components/useUserSwitched'

export default function AccountPage({ me }: { me: Me }) {
  const { t } = useTranslation()
  const switched = useUserSwitched()
  const signOut = useSignOut()
  return (
    <>
      <header className="page-head"><h1>{t('account.title')}</h1><p>{t('account.subtitle')}</p></header>
      <section className="account-card" aria-label={t('account.title')}>
        <div><span className="muted">{t('account.name')}</span><div style={{ fontWeight: 600, fontSize: 18 }}>{me.displayName}</div></div>
        <div>
          <span className="muted">{t('account.capabilities')}</span>
          {me.capabilities.length === 0 && me.adminDepartmentIds.length === 0
            ? <div>{t('account.none')}</div>
            : (
              <ul style={{ margin: '4px 0 0', paddingLeft: 20 }}>
                {me.capabilities.map((c) => <li key={c}>{t(`capability.${c}`, { defaultValue: c })}</li>)}
                {me.adminDepartmentIds.length > 0 && <li>{t('account.adminDepartments', { count: me.adminDepartmentIds.length })}</li>}
              </ul>
            )}
        </div>
        <div><span className="muted" id="acc-lang">{t('account.language')}</span><LanguageToggle /></div>
        <div><button type="button" className="btn btn-secondary" onClick={() => void signOut()}>{t('auth.signOut')}</button></div>
        {import.meta.env.DEV && <DevUserSwitcher currentUserId={me.id} onSwitched={switched} />}
      </section>
    </>
  )
}
