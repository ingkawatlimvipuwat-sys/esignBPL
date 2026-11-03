import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAdminAudit } from '../../api/adminHooks'
import { currentLang } from '../../i18n'
import { formatDateTime } from '../../i18n/format'

export function AuditSection() {
  const { t, i18n } = useTranslation()
  const [page, setPage] = useState(1)
  const q = useAdminAudit(page)
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1
  return (
    <section aria-labelledby="audit-h">
      <h2 id="audit-h">{t('admin.tabs.audit')}</h2>
      <p className="muted">{t('admin.audit.help')}</p>
      {q.isPending ? <p role="status">{t('common.loading')}</p> : q.isError ? <div className="banner banner-error" role="alert">{t('common.error')}</div>
        : q.data.items.length === 0 ? <p className="muted">{t('admin.audit.none')}</p> : (
          <div className="panel table-wrap">
            <table className="register-table">
              <thead><tr><th scope="col">{t('admin.audit.when')}</th><th scope="col">{t('admin.audit.who')}</th><th scope="col">{t('admin.audit.event')}</th><th scope="col">{t('admin.audit.detail')}</th></tr></thead>
              <tbody>
                {q.data.items.map((e) => {
                  const json = JSON.stringify(e.summary)
                  return (
                    <tr key={e.id}>
                      <td className="nowrap"><time dateTime={e.occurredAt}>{formatDateTime(e.occurredAt, currentLang())}</time></td>
                      <td>{e.actorDisplayName ?? t('detail.system')}</td>
                      <td>{i18n.exists(`activity.${e.eventType}`) ? t(`activity.${e.eventType}`) : e.eventType}</td>
                      <td><code className="wrap-any" title={json}>{json.length > 120 ? `${json.slice(0, 120)}…` : json}</code></td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      <nav className="pager" aria-label={t('common.paging')}>
        <button type="button" className="btn btn-secondary" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>{t('common.previous')}</button>
        <span>{t('common.pageOf', { page, pages })}</span>
        <button type="button" className="btn btn-secondary" disabled={page >= pages} onClick={() => setPage((p) => p + 1)}>{t('common.next')}</button>
      </nav>
    </section>
  )
}
