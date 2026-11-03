import { NavLink } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { Me } from '../api/types'
import { navItems } from './nav'

export function BottomTabs({ me, actionCount }: { me: Me; actionCount?: number }) {
  const { t } = useTranslation()
  const { phone } = navItems(me, actionCount)
  return (
    <nav aria-label={t('nav.main')} className="bottom-tabs">
      {phone.map(({ to, labelKey, shortKey, Icon, end, badge }) => (
        <NavLink key={to} to={to} end={end}>
          <Icon aria-hidden="true" size={24} strokeWidth={1.8} />
          <span>{t(shortKey ?? labelKey)}</span>
          {badge ? <span className="count count-alert count-tab">{badge}</span> : null}
        </NavLink>
      ))}
    </nav>
  )
}
