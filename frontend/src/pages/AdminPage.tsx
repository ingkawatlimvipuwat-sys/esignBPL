import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { Me } from '../api/types'
import { Tabs } from '../components/Tabs'
import { AuditSection } from './admin/AuditSection'
import { MembershipsSection } from './admin/MembershipsSection'
import { RolesSection } from './admin/RolesSection'
import { TypesSection } from './admin/TypesSection'
import { UsersSection } from './admin/UsersSection'
import NotFoundPage from './NotFoundPage'

type Tab = 'types' | 'roles' | 'memberships' | 'users' | 'audit'

/** Records administrators get every section; department administrators only the memberships of their departments; MD, VP and
 *  technical administrators (AssignRestrictedRoles, D-033) only MD-role memberships. The API enforces all of them. */
export default function AdminPage({ me }: { me: Me }) {
  const { t } = useTranslation()
  const records = me.capabilities.includes('RecordsAdministration')
  const deptAdmin = me.adminDepartmentIds.length > 0
  const assigner = me.capabilities.includes('AssignRestrictedRoles')
  const tabs: { id: Tab; label: string }[] = records
    ? [{ id: 'types', label: t('admin.tabs.types') }, { id: 'roles', label: t('admin.tabs.roles') }, { id: 'memberships', label: t('admin.tabs.memberships') },
      { id: 'users', label: t('admin.tabs.users') }, { id: 'audit', label: t('admin.tabs.audit') }]
    : [{ id: 'memberships', label: t('admin.tabs.memberships') }]
  const [tab, setTab] = useState<Tab>(tabs[0].id)
  if (!records && !deptAdmin && !assigner) return <NotFoundPage />
  return (
    <>
      <header className="page-head">
        <h1>{t('nav.admin')}</h1>
        <p>{records ? t('admin.subtitle') : deptAdmin ? t('admin.subtitleDept') : t('admin.subtitleAssigner')}</p>
      </header>
      {tabs.length > 1 && <Tabs idPrefix="admin" label={t('admin.tabsLabel')} selected={tab} onSelect={setTab} tabs={tabs} />}
      <div role="tabpanel" id="admin-panel" aria-labelledby={`admin-tab-${tab}`} className="admin-panel">
        {tab === 'types' && records && <TypesSection />}
        {tab === 'roles' && records && <RolesSection />}
        {tab === 'memberships' && <MembershipsSection me={me} records={records} />}
        {tab === 'users' && records && <UsersSection />}
        {tab === 'audit' && records && <AuditSection />}
      </div>
    </>
  )
}
