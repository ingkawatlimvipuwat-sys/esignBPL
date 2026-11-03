import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { CircleCheck } from 'lucide-react'
import { useMyActions } from '../api/hooks'
import type { ActionItem, ActionKind } from '../api/types'
import { EmptyState } from '../components/EmptyState'
import { formatDateTime } from '../i18n/format'
import { currentLang } from '../i18n'

const TABS: { kind: ActionKind; labelKey: string }[] = [
  { kind: 'confirm_registration', labelKey: 'myActions.toConfirm' },
  { kind: 'exclusion_request', labelKey: 'myActions.exclusionRequests' },
]

function ActionRow({ item }: { item: ActionItem }) {
  const { t } = useTranslation()
  const isConfirm = item.kind === 'confirm_registration'
  return (
    <li className="row" style={{ listStyle: 'none' }}>
      <div className="row-main">
        <div className="row-meta"><span className="ref">{item.reference}</span></div>
        <Link className="row-title" to={`/documents/${item.documentId}`}>{item.title}</Link>
        <span className="muted">
          {isConfirm
            ? t('myActions.confirmMeta', { when: formatDateTime(item.createdAt, currentLang()) })
            : t('myActions.exclusionMeta', { by: item.requestedByDisplayName ?? t('common.unknown'), target: item.targetUserDisplayName ?? t('common.unknown') })}
        </span>
        {!isConfirm && item.reason && <span className="muted">{t('myActions.reason', { reason: item.reason })}</span>}
      </div>
      <Link className={isConfirm ? 'btn btn-primary' : 'btn btn-secondary'} to={`/documents/${item.documentId}`}>
        {t(isConfirm ? 'actions.confirmRegistration' : 'actions.reviewRequest')}
      </Link>
    </li>
  )
}

export default function MyActionsPage() {
  const { t } = useTranslation()
  const { data, isPending, isError, refetch } = useMyActions()
  const [tab, setTab] = useState<ActionKind>('confirm_registration')

  return (
    <>
      <header className="page-head">
        <h1>{t('myActions.title')}</h1>
        <p>{t('myActions.subtitle')}</p>
      </header>

      {isPending && <p role="status">{t('common.loading')}</p>}
      {isError && (
        <div className="banner banner-error" role="alert">
          {t('common.error')} <button type="button" className="btn btn-secondary" onClick={() => void refetch()}>{t('common.retry')}</button>
        </div>
      )}
      {data && (
        <>
          <div role="tablist" aria-label={t('myActions.tabsLabel')} className="tabs">
            {TABS.map(({ kind, labelKey }) => (
              <button key={kind} type="button" role="tab" id={`tab-${kind}`} aria-selected={tab === kind} aria-controls="actions-panel" className="tab" onClick={() => setTab(kind)}>
                <span>{t(labelKey)}</span>
                <span className="count">{data.items.filter((i) => i.kind === kind).length}</span>
              </button>
            ))}
          </div>
          {data.truncated && <div className="banner" role="status">{t('myActions.truncated')}</div>}
          <section id="actions-panel" role="tabpanel" aria-labelledby={`tab-${tab}`} className="panel">
            {(() => {
              const rows = data.items.filter((i) => i.kind === tab)
              return rows.length === 0
                ? <EmptyState icon={CircleCheck} title={t('myActions.emptyTitle')} body={t('myActions.emptyBody')} />
                : <ul style={{ margin: 0, padding: 0 }}>{rows.map((i) => <ActionRow key={`${i.kind}-${i.requestId ?? i.documentId}`} item={i} />)}</ul>
            })()}
          </section>
        </>
      )}
    </>
  )
}
