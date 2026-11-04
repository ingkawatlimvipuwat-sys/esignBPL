import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { ApiError } from '../../api/client'
import { useAdminDepartments, useAdminMemberships, useAdminRoles, useAddMembership, useRemoveMembership } from '../../api/adminHooks'
import { useLookups } from '../../api/hooks'
import type { AdminMembership, Me, Principal } from '../../api/types'
import { PrincipalPicker } from '../../components/PrincipalPicker'
import { errorMessage } from '../../lib/errors'

export function MembershipsSection({ me, records }: { me: Me; records: boolean }) {
  const { t, i18n } = useTranslation()
  const th = i18n.language === 'th'
  const [user, setUser] = useState<Principal | null>(null)
  const [role, setRole] = useState<Principal | null>(null)
  const [roleId, setRoleId] = useState('')
  const [departmentId, setDepartmentId] = useState('')
  const [confirmId, setConfirmId] = useState<string | null>(null)
  const roles = useAdminRoles(records)
  const adminDepts = useAdminDepartments(records)
  const lookups = useLookups()
  const list = useAdminMemberships(user?.id)
  const add = useAddMembership()
  const remove = useRemoveMembership()

  const departments = records ? (adminDepts.data ?? []).filter((d) => d.isActive) : (lookups.data?.departments ?? []).filter((d) => me.adminDepartmentIds.includes(d.id))
  const deptName = (id: string | null) => {
    if (!id) return t('admin.memberships.orgWide')
    const d = departments.find((x) => x.id === id) ?? (adminDepts.data ?? []).find((x) => x.id === id) ?? (lookups.data?.departments ?? []).find((x) => x.id === id)
    return d ? (th ? d.nameTh : d.nameEn) : id
  }
  const roleName = (m: AdminMembership) => {
    const r = roles.data?.find((x) => x.id === m.roleId)
    return r ? (th ? r.nameTh : r.nameEn) : m.roleKey
  }
  // MD, VP and technical administrators may assign the MD role organisation-wide (D-033); records administrators may assign anything.
  const assigner = !records && me.capabilities.includes('AssignRestrictedRoles')
  const orgWideAllowed = records || assigner
  const firstDept = !orgWideAllowed && departments.length === 1 ? departments[0].id : ''
  const limitedError = (e: unknown) => !records && !assigner && e instanceof ApiError && e.status === 403 ? t('admin.memberships.deptRoleOnly') : errorMessage(t, e, 'admin.errors')
  const chosenRoleId = records ? roleId : role?.id ?? ''
  function submit(e: FormEvent) {
    e.preventDefault()
    if (!user || !chosenRoleId) return
    add.mutate({ userId: user.id, roleId: chosenRoleId, departmentId: departmentId || firstDept || null }, { onSuccess: () => { setRoleId(''); setRole(null) } })
  }
  return (
    <section aria-labelledby="mem-h">
      <h2 id="mem-h">{t('admin.memberships.title')}</h2>
      {(records || me.adminDepartmentIds.length > 0) && <p className="muted">{records ? t('admin.memberships.help') : t('admin.memberships.helpDept')}</p>}
      {assigner && <p className="muted">{t('admin.memberships.helpAssigner')}</p>}
      <PrincipalPicker label={t('admin.memberships.searchUser')} kinds={['User']} value={user} onChange={(u) => { setUser(u); add.reset(); remove.reset() }} />
      {user && (
        <>
          {remove.isError && <div className="banner banner-error" role="alert">{limitedError(remove.error)}</div>}
          {list.isPending ? <p role="status">{t('common.loading')}</p> : list.isError ? <div className="banner banner-error" role="alert">{t('common.error')}</div>
            : list.data.length === 0 ? <p className="muted">{t('admin.memberships.none', { name: user.displayName })}</p> : (
              <div className="panel table-wrap">
                <table className="register-table">
                  <caption className="vh">{t('admin.memberships.of', { name: user.displayName })}</caption>
                  <thead><tr><th scope="col">{t('admin.roles.role')}</th><th scope="col">{t('admin.memberships.department')}</th><th scope="col"><span className="vh">{t('admin.memberships.remove')}</span></th></tr></thead>
                  <tbody>
                    {list.data.map((m) => (
                      <tr key={m.id}>
                        <td>{roleName(m)}</td><td>{deptName(m.departmentId)}</td>
                        <td>
                          {confirmId === m.id ? (
                            <span className="chipgroup confirm">
                              <button type="button" className="btn btn-primary" disabled={remove.isPending}
                                onClick={() => remove.mutate(m.id, { onSettled: () => setConfirmId(null) })}>{t('admin.memberships.removeYes')}</button>
                              <button type="button" className="btn btn-secondary" onClick={() => setConfirmId(null)}>{t('common.cancel')}</button>
                            </span>
                          ) : (
                            <button type="button" className="btn btn-secondary" aria-label={t('admin.memberships.removeNamed', { role: roleName(m), name: user.displayName })} onClick={() => setConfirmId(m.id)}>{t('admin.memberships.remove')}</button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          <form className="card inline-card" onSubmit={submit} aria-labelledby="addmem-h">
            <h3 id="addmem-h">{t('admin.memberships.add', { name: user.displayName })}</h3>
            {records ? (
              <div className="field"><label htmlFor="mem-role">{t('admin.roles.role')}</label>
                <select id="mem-role" value={roleId} onChange={(e) => setRoleId(e.target.value)} required>
                  <option value="">{t('form.choose')}</option>
                  {(roles.data ?? []).filter((r) => r.isEnabled).map((r) => <option key={r.id} value={r.id}>{th ? r.nameTh : r.nameEn}{r.isRestricted ? ` · ${t('admin.roles.restricted')}` : ''}</option>)}
                </select></div>
            ) : (
              <><PrincipalPicker label={t('admin.memberships.roleSearch')} kinds={['Role']} value={role} onChange={setRole} />
                {me.adminDepartmentIds.length > 0 && <p className="muted">{t('admin.memberships.deptRoleOnly')}</p>}</>
            )}
            <div className="field"><label htmlFor="mem-dept">{t('admin.memberships.department')}</label>
              <select id="mem-dept" value={departmentId || firstDept} required={!orgWideAllowed} onChange={(e) => setDepartmentId(e.target.value)}>
                {orgWideAllowed && <option value="">{t('admin.memberships.orgWide')}</option>}
                {!orgWideAllowed && <option value="">{t('form.choose')}</option>}
                {departments.map((d) => <option key={d.id} value={d.id}>{th ? d.nameTh : d.nameEn}</option>)}
              </select></div>
            {add.isError && <div className="banner banner-error" role="alert">{limitedError(add.error)}</div>}
            {add.isSuccess && <div className="banner" role="status">{t('admin.memberships.added')}</div>}
            <div className="form-actions"><button type="submit" className="btn btn-primary" disabled={add.isPending || !chosenRoleId}>{t('admin.memberships.addSubmit')}</button></div>
          </form>
        </>
      )}
    </section>
  )
}
