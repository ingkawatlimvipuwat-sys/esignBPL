import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Lock } from 'lucide-react'
import { useAdminDepartments, useAdminRoles, useCreateDepartment, useUpdateDepartment, useUpdateRole } from '../../api/adminHooks'
import type { AdminDepartment, AdminRole } from '../../api/types'
import { Switch } from '../../components/Switch'
import { errorMessage } from '../../lib/errors'

function RoleRow({ r, onError }: { r: AdminRole; onError: (e: unknown) => void }) {
  const { t, i18n } = useTranslation()
  const update = useUpdateRole()
  const name = i18n.language === 'th' ? r.nameTh : r.nameEn
  return (
    <tr>
      <td><strong>{name}</strong>
        {r.isRestricted && <span className="chip chip-restricted"><Lock aria-hidden="true" size={12} />{t('admin.roles.restricted')}</span>}
        <div className="muted num">{r.key}</div></td>
      <td>{r.capabilities.length === 0 ? <span className="muted">{t('admin.roles.noCapabilities')}</span>
        : <ul className="plain caps">{r.capabilities.map((c) => <li key={c}>{t(`capability.${c}`)}</li>)}</ul>}</td>
      <td className="num">{r.memberCount}</td>
      <td><Switch pending={update.isPending} checked={r.isEnabled} label={t('admin.roles.enabledFor', { name })} hint={r.isEnabled ? t('admin.roles.enabled') : t('admin.roles.disabled')}
        onChange={(v) => update.mutate({ id: r.id, body: { nameEn: r.nameEn, nameTh: r.nameTh, isEnabled: v } }, { onError })} /></td>
    </tr>
  )
}

function DepartmentRow({ d, onError }: { d: AdminDepartment; onError: (e: unknown) => void }) {
  const { t, i18n } = useTranslation()
  const update = useUpdateDepartment()
  const [editing, setEditing] = useState(false)
  const [en, setEn] = useState(d.nameEn)
  const [th, setTh] = useState(d.nameTh)
  const name = i18n.language === 'th' ? d.nameTh : d.nameEn
  return (
    <>
      <tr>
        <td className="num">{d.code}</td>
        <td>{name}</td>
        <td><Switch pending={update.isPending} checked={d.isActive} label={t('admin.departments.activeFor', { name })} hint={d.isActive ? t('admin.active') : t('admin.inactive')}
          onChange={(v) => update.mutate({ id: d.id, body: { nameEn: d.nameEn, nameTh: d.nameTh, isActive: v } }, { onError })} /></td>
        <td><button type="button" className="btn btn-secondary" aria-expanded={editing} onClick={() => { setEn(d.nameEn); setTh(d.nameTh); setEditing((v) => !v) }}>{t('admin.edit')}</button></td>
      </tr>
      {editing && (
        <tr className="edit-row"><td colSpan={4}>
          <form className="inline-form" onSubmit={(e) => { e.preventDefault(); update.mutate({ id: d.id, body: { nameEn: en, nameTh: th, isActive: d.isActive } }, { onSuccess: () => setEditing(false), onError }) }}>
            <div className="field"><label htmlFor={`dn-en-${d.id}`}>{t('admin.nameEn')}</label><input id={`dn-en-${d.id}`} value={en} maxLength={100} required onChange={(e) => setEn(e.target.value)} /></div>
            <div className="field"><label htmlFor={`dn-th-${d.id}`}>{t('admin.nameTh')}</label><input id={`dn-th-${d.id}`} value={th} maxLength={100} required onChange={(e) => setTh(e.target.value)} /></div>
            <button type="submit" className="btn btn-primary" disabled={update.isPending}>{t('admin.save')}</button>
            <button type="button" className="btn btn-secondary" onClick={() => setEditing(false)}>{t('common.cancel')}</button>
          </form>
        </td></tr>
      )}
    </>
  )
}

function CreateDepartment({ onError }: { onError: (e: unknown) => void }) {
  const { t } = useTranslation()
  const create = useCreateDepartment()
  const [code, setCode] = useState('')
  const [en, setEn] = useState('')
  const [th, setTh] = useState('')
  function submit(e: FormEvent) {
    e.preventDefault()
    create.mutate({ code: code.trim(), nameEn: en.trim(), nameTh: th.trim() }, { onSuccess: () => { setCode(''); setEn(''); setTh('') }, onError })
  }
  return (
    <form className="card inline-card" onSubmit={submit} aria-labelledby="newdept-h">
      <h3 id="newdept-h">{t('admin.departments.add')}</h3>
      <div className="inline-form">
        <div className="field"><label htmlFor="nd-code">{t('admin.departments.code')}</label><input id="nd-code" value={code} maxLength={40} required onChange={(e) => setCode(e.target.value)} /></div>
        <div className="field"><label htmlFor="nd-en">{t('admin.nameEn')}</label><input id="nd-en" value={en} maxLength={100} required onChange={(e) => setEn(e.target.value)} /></div>
        <div className="field"><label htmlFor="nd-th">{t('admin.nameTh')}</label><input id="nd-th" value={th} maxLength={100} required onChange={(e) => setTh(e.target.value)} /></div>
        <button type="submit" className="btn btn-primary" disabled={create.isPending}>{t('admin.departments.create')}</button>
      </div>
    </form>
  )
}

export function RolesSection() {
  const { t } = useTranslation()
  const roles = useAdminRoles()
  const depts = useAdminDepartments()
  const [err, setErr] = useState<unknown>(null)
  return (
    <>
      <section aria-labelledby="roles-h">
        <h2 id="roles-h">{t('admin.roles.title')}</h2>
        <p className="muted">{t('admin.roles.help')}</p>
        {err !== null && <div className="banner banner-error" role="alert">{errorMessage(t, err, 'admin.errors')}</div>}
        {roles.isPending ? <p role="status">{t('common.loading')}</p> : roles.isError ? <div className="banner banner-error" role="alert">{t('common.error')}</div> : (
          <div className="panel table-wrap">
            <table className="register-table">
              <thead><tr><th scope="col">{t('admin.roles.role')}</th><th scope="col">{t('admin.roles.capabilities')}</th><th scope="col">{t('admin.roles.members')}</th><th scope="col">{t('admin.roles.status')}</th></tr></thead>
              <tbody>{roles.data.map((r) => <RoleRow key={r.id} r={r} onError={setErr} />)}</tbody>
            </table>
          </div>
        )}
      </section>
      <section aria-labelledby="depts-h">
        <h2 id="depts-h">{t('admin.departments.title')}</h2>
        {depts.isPending ? <p role="status">{t('common.loading')}</p> : depts.isError ? <div className="banner banner-error" role="alert">{t('common.error')}</div> : (
          <div className="panel table-wrap">
            <table className="register-table">
              <thead><tr><th scope="col">{t('admin.departments.code')}</th><th scope="col">{t('admin.departments.name')}</th><th scope="col">{t('admin.roles.status')}</th><th scope="col"><span className="vh">{t('admin.edit')}</span></th></tr></thead>
              <tbody>{depts.data.map((d) => <DepartmentRow key={d.id} d={d} onError={setErr} />)}</tbody>
            </table>
          </div>
        )}
        <CreateDepartment onError={setErr} />
      </section>
    </>
  )
}
