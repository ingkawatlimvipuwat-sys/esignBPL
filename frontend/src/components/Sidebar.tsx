import { NavLink } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { Me } from '../api/types'
import { DevUserSwitcher } from './DevUserSwitcher'
import { LanguageToggle } from './LanguageToggle'
import { navItems } from './nav'
import { useSignOut } from './useSignOut'

export const initials = (name: string) =>
  name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => Array.from(p)[0]).join('').toUpperCase()

export function Sidebar({ me, actionCount, onUserSwitched }: { me: Me; actionCount?: number; onUserSwitched?: () => void }) {
  const { t } = useTranslation()
  const signOut = useSignOut()
  const { main } = navItems(me, actionCount)
  return (
    <aside className="sidebar">
      <div className="sidebar-brand">
        <img src="/brand/bpl-mark-white.png" alt="BPL" />
        <div className="sidebar-title"><strong>{t('app.name')}</strong><span>{t('app.tagline')}</span></div>
      </div>
      <nav aria-label={t('nav.main')} className="nav-list">
        {main.map(({ to, labelKey, Icon, end, badge }) => (
          <NavLink key={to} to={to} end={end} className="nav-link">
            <Icon aria-hidden="true" size={20} strokeWidth={1.6} />
            <span style={{ flexGrow: 1 }}>{t(labelKey)}</span>
            {badge ? <span className="count" style={{ background: 'var(--bpl-blood-red)', color: '#fff' }}>{badge}</span> : null}
          </NavLink>
        ))}
      </nav>
      <div className="sidebar-foot">
        {import.meta.env.DEV && <DevUserSwitcher currentUserId={me.id} onSwitched={onUserSwitched} />}
        <LanguageToggle />
        <NavLink to="/account" className="user-block" aria-label={`${t('nav.account')}: ${me.displayName}`}>
          <span className="avatar" aria-hidden="true">{initials(me.displayName)}</span>
          <span className="user-name">{me.displayName}</span>
        </NavLink>
        <button type="button" className="btn btn-secondary sidebar-signout" onClick={() => void signOut()}>{t('auth.signOut')}</button>
      </div>
    </aside>
  )
}
