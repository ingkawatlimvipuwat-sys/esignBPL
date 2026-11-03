import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAdminUsers, useSetUserActive } from '../../api/adminHooks'
import { Switch } from '../../components/Switch'
import { errorMessage } from '../../lib/errors'
import { useDebounced } from '../../lib/hooks'

/** GET /admin/users returns a bare array of at most this many rows (AdminUserEndpoints.PageSize); a full page means more may follow. */
const USERS_PAGE_SIZE = 50

export function UsersSection() {
  const { t } = useTranslation()
  const [text, setText] = useState('')
  const [page, setPage] = useState(1)
  const q = useDebounced(text.trim(), 300)
  const users = useAdminUsers(q, page)
  const setActive = useSetUserActive()
  const [confirmId, setConfirmId] = useState<string | null>(null)
  return (
    <section aria-labelledby="users-h">
      <h2 id="users-h">{t('admin.tabs.users')}</h2>
      <p className="muted">{t('admin.users.help')}</p>
      <div className="field"><label htmlFor="users-q">{t('admin.users.search')}</label>
        <input id="users-q" type="search" value={text} onChange={(e) => { setText(e.target.value); setPage(1) }} /></div>
      {setActive.isError && <div className="banner banner-error" role="alert">{errorMessage(t, setActive.error, 'admin.errors')}</div>}
      {users.isPending ? <p role="status">{t('common.loading')}</p> : users.isError ? <div className="banner banner-error" role="alert">{t('common.error')}</div>
        : users.data.length === 0 ? <p className="muted">{t('admin.users.none')}</p> : (
          <div className="panel table-wrap">
            <table className="register-table">
              <thead><tr><th scope="col">{t('admin.users.name')}</th><th scope="col">{t('admin.users.memberships')}</th><th scope="col">{t('admin.roles.status')}</th></tr></thead>
              <tbody>
                {users.data.map((u) => (
                  <tr key={u.id}>
                    <td><strong>{u.displayName}</strong></td>
                    <td className="num">{u.memberships.length}</td>
                    <td>
                      {confirmId === u.id ? (
                        <span className="chipgroup confirm">
                          <span>{t('admin.users.deactivateConfirm', { name: u.displayName })}</span>
                          <button type="button" className="btn btn-primary" onClick={() => setActive.mutate({ id: u.id, isActive: false }, { onSettled: () => setConfirmId(null) })}>{t('admin.users.deactivate')}</button>
                          <button type="button" className="btn btn-secondary" onClick={() => setConfirmId(null)}>{t('common.cancel')}</button>
                        </span>
                      ) : (
                        <Switch pending={setActive.isPending} checked={u.isActive} label={t('admin.users.activeFor', { name: u.displayName })} hint={u.isActive ? t('admin.active') : t('admin.inactive')}
                          onChange={(v) => { setActive.reset(); if (v) setActive.mutate({ id: u.id, isActive: true }); else setConfirmId(u.id) }} />
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      <nav className="pager" aria-label={t('common.paging')}>
        <button type="button" className="btn btn-secondary" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>{t('common.previous')}</button>
        <span>{t('common.page', { page })}</span>
        <button type="button" className="btn btn-secondary" disabled={(users.data?.length ?? 0) < USERS_PAGE_SIZE} onClick={() => setPage((p) => p + 1)}>{t('common.next')}</button>
      </nav>
    </section>
  )
}
