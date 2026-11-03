import { useTranslation } from 'react-i18next'
import { LanguageToggle } from './LanguageToggle'
import { DevUserSwitcher } from './DevUserSwitcher'
import { useUserSwitched } from './useUserSwitched'

/** Production sign-in is a server redirect to the identity provider; the server accepts local return paths only. */
export const loginHref = (path: string) => `/auth/login?returnUrl=${encodeURIComponent(path)}`

export function SignInRequired() {
  const { t } = useTranslation()
  const switched = useUserSwitched()
  return (
    <main className="gate">
      <img src="/brand/bpl-logo.png" alt="BPL" style={{ height: 48 }} />
      <h1>{t('auth.signInTitle')}</h1>
      <p>{t('auth.signInBody')}</p>
      {import.meta.env.DEV
        ? <DevUserSwitcher onSwitched={switched} />
        : <a className="btn btn-primary" href={loginHref(window.location.pathname + window.location.search)}>{t('auth.signInLink')}</a>}
      <LanguageToggle />
    </main>
  )
}

export function SignInPlaceholder() {
  const { t } = useTranslation()
  return (
    <main className="gate">
      <h1>{t('auth.signInTitle')}</h1>
      <p>{t('auth.signInPlaceholder')}</p>
    </main>
  )
}

export function AccountInactive() {
  const { t } = useTranslation()
  return (
    <main className="gate">
      <h1>{t('auth.inactiveTitle')}</h1>
      <p>{t('auth.inactiveBody')}</p>
      <LanguageToggle />
    </main>
  )
}
