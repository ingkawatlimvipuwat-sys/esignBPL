import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api, clearXsrf } from '../api/client'
import type { DevUser } from '../api/types'

/** DEVELOPMENT ONLY. Rendered solely when import.meta.env.DEV; the API exposes /dev/* only in Development. */
export function DevUserSwitcher({ currentUserId, onSwitched }: { currentUserId?: string; onSwitched?: () => void }) {
  const { t } = useTranslation()
  const [users, setUsers] = useState<DevUser[] | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let live = true
    api<DevUser[]>('/dev/users').then((u) => { if (live) setUsers(u) }, () => { if (live) setFailed(true) })
    return () => { live = false }
  }, [])

  async function pick(id: string) {
    if (!id || id === currentUserId) return
    try {
      await api<void>('/dev/login', { method: 'POST', body: JSON.stringify({ userId: id }) })
    } catch { setFailed(true); return }
    clearXsrf()   // the antiforgery token is bound to the identity
    onSwitched?.()
  }

  return (
    <div className="dev-switcher">
      <strong>{t('dev.title')}</strong>
      {failed && <span role="alert">{t('dev.loadFailed')}</span>}
      {users && (
        <label>
          <span className="vh">{t('dev.switchUser')}</span>
          <select aria-label={t('dev.switchUser')} value={currentUserId ?? ''} onChange={(e) => void pick(e.target.value)}>
            {!currentUserId && <option value="" disabled>{t('dev.switchUser')}</option>}
            {users.map((u) => <option key={u.id} value={u.id}>{u.displayName} ({u.roleSummary || u.key})</option>)}
          </select>
        </label>
      )}
      <span style={{ color: 'var(--bpl-grey)' }}>{t('dev.hint')}</span>
    </div>
  )
}
