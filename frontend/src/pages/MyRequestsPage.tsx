import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Send } from 'lucide-react'
import { useMyRequests } from '../api/hooks'
import type { DocumentListItem } from '../api/types'
import { EmptyState } from '../components/EmptyState'
import { StatusChip } from '../components/StatusChip'
import { Tabs } from '../components/Tabs'
import { TypeChip } from '../components/TypeChip'
import { formatDateTime } from '../i18n/format'
import { currentLang } from '../i18n'

type Filter = 'unfinished' | 'finished' | 'all'
// GET /my/requests has no status filter, so the tabs filter the loaded page (up to 100 newest) client-side.
const matches: Record<Filter, (d: DocumentListItem) => boolean> = {
  unfinished: (d) => d.status === 'Draft',
  finished: (d) => d.status === 'Registered',
  all: () => true,
}

export default function MyRequestsPage() {
  const { t, i18n } = useTranslation()
  const [tab, setTab] = useState<Filter>('unfinished')
  const { data, isPending, isError, refetch } = useMyRequests()
  const th = i18n.language === 'th'
  const rows = data?.items.filter(matches[tab]) ?? []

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
          <Tabs idPrefix="requests" label={t('myRequests.tabsLabel')} selected={tab} onSelect={setTab}
            tabs={(['unfinished', 'finished', 'all'] as Filter[]).map((id) => ({ id, label: t(`myRequests.${id}`), count: data.items.filter(matches[id]).length }))} />
          <section id="requests-panel" role="tabpanel" aria-labelledby={`requests-tab-${tab}`} className="panel">
            {rows.length === 0
              ? <EmptyState icon={Send} title={t(data.items.length === 0 ? 'myRequests.emptyTitle' : 'myRequests.emptyFiltered')} body={data.items.length === 0 ? t('myRequests.emptyBody') : undefined} />
              : (
                <ul style={{ margin: 0, padding: 0 }}>
                  {rows.map((d) => (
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
              )}
          </section>
        </>
      )}
    </>
  )
}
