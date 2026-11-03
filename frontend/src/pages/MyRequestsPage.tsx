import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Send } from 'lucide-react'
import { useMyRequests } from '../api/hooks'
import { EmptyState } from '../components/EmptyState'
import { StatusChip } from '../components/StatusChip'
import { TypeChip } from '../components/TypeChip'
import { formatDateTime } from '../i18n/format'
import { currentLang } from '../i18n'

export default function MyRequestsPage() {
  const { t, i18n } = useTranslation()
  const [page, setPage] = useState(1)
  const { data, isPending, isError, refetch } = useMyRequests(page)
  const th = i18n.language === 'th'
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <>
      <header className="page-head">
        <h1>{t('myRequests.title')}</h1>
        <p>{t('myRequests.subtitle')}</p>
      </header>
      {isPending && <p role="status">{t('common.loading')}</p>}
      {isError && (
        <div className="banner banner-error" role="alert">
          {t('common.error')} <button type="button" className="btn btn-secondary" onClick={() => void refetch()}>{t('common.retry')}</button>
        </div>
      )}
      {data && (data.items.length === 0
        ? <section className="panel"><EmptyState icon={Send} title={t('myRequests.emptyTitle')} body={t('myRequests.emptyBody')} /></section>
        : (
          <>
            <section className="panel" aria-label={t('myRequests.title')}>
              <ul style={{ margin: 0, padding: 0 }}>
                {data.items.map((d) => (
                  <li key={d.id} className="row" style={{ listStyle: 'none' }}>
                    <div className="row-main">
                      <div className="row-meta">
                        <TypeChip label={th ? d.typeNameTh : d.typeNameEn} />
                        <span className="ref">{d.reference}</span>
                        <StatusChip status={d.status} />
                      </div>
                      <Link className="row-title" to={`/documents/${d.id}`}>{d.title}</Link>
                      <span className="muted">
                        {th ? d.departmentNameTh : d.departmentNameEn} · {t('myRequests.createdOn', { date: formatDateTime(d.createdAt, currentLang()) })}
                      </span>
                    </div>
                  </li>
                ))}
              </ul>
            </section>
            {pages > 1 && (
              <nav className="tabs" aria-label={t('myRequests.title')}>
                <button type="button" className="tab" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('common.previous')}</button>
                <span className="muted" style={{ alignSelf: 'center' }}>{t('common.pageOf', { page, pages })}</span>
                <button type="button" className="tab" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('common.next')}</button>
              </nav>
            )}
          </>
        ))}
    </>
  )
}
