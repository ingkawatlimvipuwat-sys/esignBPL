import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { Me } from '../api/types'
import { BottomTabs } from './BottomTabs'
import { LanguageToggle } from './LanguageToggle'
import { Sidebar, initials } from './Sidebar'

export function AppShell({ me, children, actionCount, onUserSwitched }: { me: Me; children: ReactNode; actionCount?: number; onUserSwitched?: () => void }) {
  const { t } = useTranslation()
  return (
    <div className="shell">
      <Sidebar me={me} actionCount={actionCount} onUserSwitched={onUserSwitched} />
      <header className="topbar">
        <img src="/brand/bpl-mark.png" alt="BPL" />
        <strong>{t('app.name')}</strong>
        <LanguageToggle />
        <Link to="/account" className="avatar" aria-label={`${t('nav.account')}: ${me.displayName}`} style={{ background: 'var(--bpl-black-grey)', textDecoration: 'none' }}>{initials(me.displayName)}</Link>
      </header>
      <main className="content">{children}</main>
      <BottomTabs me={me} actionCount={actionCount} />
    </div>
  )
}
