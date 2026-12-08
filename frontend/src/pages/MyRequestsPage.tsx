import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Send } from 'lucide-react'
import { useMyRequests } from '../api/hooks'
import { EmptyState } from '../components/EmptyState'
import { StatusChip } from '../components/StatusChip'
import { Tabs } from '../components/Tabs'
import { TypeChip } from '../components/TypeChip'
import { formatDateTime } from '../i18n/format'
import { currentLang } from '../i18n'

type Filter = 'unfinished' | 'finished' | 'all'
const statusOf = { unfinished: 'notFinished', finished: 'finished', all: undefined } as const

export default function MyRequestsPage() {
  const { t, i18n } = useTranslation()
  const [tab, setTab] = useState<Filter>('unfinished')
  const [page, setPage] = useState(1)
  const { data, isPending, isError, refetch } = useMyRequests(statusOf[tab], page)
  const th = i18n.language === 'th'
  const rows = data?.items ?? []
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1
  const select = (id: Filter) => { setTab(id); setPage(1) }
  const countOf = { unfinished: data?.counts.notFinished, finished: data?.counts.finished, all: data?.counts.all }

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
      {data && (
        <>
          <Tabs idPrefix="requests" label={t('myRequests.tabsLabel')} selected={tab} onSelect={select}
            tabs={(['unfinished', 'finished', 'all'] as Filter[]).map((id) => ({ id, label: t(`myRequests.${id}`), count: countOf[id] }))} />
          <section id="requests-panel" role="tabpanel" aria-labelledby={`requests-tab-${tab}`} className="panel">
            {rows.length === 0
              ? <EmptyState icon={Send} title={t(data.counts.all === 0 ? 'myRequests.emptyTitle' : 'myRequests.emptyFiltered')} body={data.counts.all === 0 ? t('myRequests.emptyBody') : undefined} />
              : (
                <ul className="plain-list">
                  {rows.map((d) => (
                    <li key={d.id} className="row row-plain">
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
                        {data.waitingOn?.[d.id]?.length ? <span className="muted">{t('myRequests.waitingOn', { names: data.waitingOn[d.id].join(', ') })}</span> : null}
                      </div>
                    </li>
                  ))}
                </ul>
              )}
          </section>
          {pages > 1 && (
            <nav className="pager" aria-label={t('common.paging')}>
              <button type="button" className="btn btn-secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('common.previous')}</button>
              <span className="muted">{t('common.pageOf', { page, pages })}</span>
              <button type="button" className="btn btn-secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('common.next')}</button>
            </nav>
          )}
        </>
      )}
    </>
  )
}
