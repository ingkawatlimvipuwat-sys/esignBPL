import type { ReactNode } from 'react'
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
        <span className="avatar" role="img" aria-label={me.displayName} style={{ background: 'var(--bpl-black-grey)' }}>{initials(me.displayName)}</span>
      </header>
      <main className="content">{children}</main>
      <BottomTabs me={me} actionCount={actionCount} />
    </div>
  )
}
