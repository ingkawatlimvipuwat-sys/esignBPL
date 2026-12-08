import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { CircleCheck } from 'lucide-react'
import { useMyActions } from '../api/hooks'
import type { ActionItem, ActionKind } from '../api/types'
import { Tabs } from '../components/Tabs'
import { EmptyState } from '../components/EmptyState'
import { formatDateTime } from '../i18n/format'
import { currentLang } from '../i18n'

type TabId = 'sign' | 'confirm' | 'verify' | 'paper' | 'exclusion'
const TABS: { id: TabId; kinds: ActionKind[]; labelKey: string }[] = [
  { id: 'sign', kinds: ['to_sign', 'assigned_not_released'], labelKey: 'myActions.toSign' },
  { id: 'confirm', kinds: ['confirm_registration'], labelKey: 'myActions.toConfirm' },
  { id: 'verify', kinds: ['verify_scan'], labelKey: 'myActions.toVerify' },
  { id: 'paper', kinds: ['finalising_failed', 'route_not_final', 'returned_for_correction', 'awaiting_signatures'], labelKey: 'myActions.paperWaiting' },
  { id: 'exclusion', kinds: ['exclusion_request'], labelKey: 'myActions.exclusionRequests' },
]
const META: Partial<Record<ActionKind, string>> = {
  verify_scan: 'myActions.verifyMeta', awaiting_signatures: 'myActions.awaitingMeta', returned_for_correction: 'myActions.returnedMeta',
  to_sign: 'myActions.toSignMeta', assigned_not_released: 'myActions.notYetMeta', route_not_final: 'myActions.notFinalMeta', finalising_failed: 'myActions.finalisingFailedMeta',
}

function ActionRow({ item }: { item: ActionItem }) {
  const { t } = useTranslation()
  const isConfirm = item.kind === 'confirm_registration'
  const meta = META[item.kind]
  if (meta) {
    const verify = item.kind === 'verify_scan'
    const toSign = item.kind === 'to_sign'
    return (
      <li className="row row-plain">
        <div className="row-main">
          <div className="row-meta"><span className="ref">{item.reference}</span></div>
          <Link className="row-title" to={`/documents/${item.documentId}`}>{item.title}</Link>
          <span className="muted">{t(meta, { when: formatDateTime(item.createdAt, currentLang()) })}</span>
        </div>
        <Link className={verify || toSign ? 'btn btn-primary' : 'btn btn-secondary'}
          to={verify ? `/documents/${item.documentId}/verify` : toSign ? `/documents/${item.documentId}/sign` : `/documents/${item.documentId}`}>
          {t(verify ? 'actions.verifyScan' : toSign ? 'actions.readAndSign' : 'actions.openDocument')}
        </Link>
      </li>
    )
  }
  return (
    <li className="row row-plain">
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
  const [chosen, setChosen] = useState<TabId | null>(null)
  const count = (id: TabId) => (data?.items ?? []).filter((i) => TABS.find((x) => x.id === id)!.kinds.includes(i.kind)).length
  // Open on the first tab that has work, until the person picks one.
  const tab: TabId = chosen ?? TABS.find((x) => count(x.id) > 0)?.id ?? 'sign'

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
          <Tabs idPrefix="actions" label={t('myActions.tabsLabel')} selected={tab} onSelect={setChosen}
            tabs={TABS.map(({ id, labelKey }) => ({ id, label: t(labelKey), count: count(id) }))} />
          {data.truncated && <div className="banner" role="status">{t('myActions.truncated')}</div>}
          <section id="actions-panel" role="tabpanel" aria-labelledby={`actions-tab-${tab}`} className="panel">
            {(() => {
              const kinds = TABS.find((x) => x.id === tab)!.kinds
              const rows = data.items.filter((i) => kinds.includes(i.kind)).sort((a, b) => kinds.indexOf(a.kind) - kinds.indexOf(b.kind))
              return rows.length === 0
                ? <EmptyState icon={CircleCheck} title={t('myActions.emptyTitle')} body={t('myActions.emptyBody')} />
                : <ul className="plain-list">{rows.map((i) => <ActionRow key={`${i.kind}-${i.requestId ?? i.documentId}`} item={i} />)}</ul>
            })()}
          </section>
        </>
      )}
    </>
  )
}
