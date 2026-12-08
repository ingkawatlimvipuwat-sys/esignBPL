import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Plus, Search, SearchX, SlidersHorizontal, X } from 'lucide-react'
import { useCreateSavedView, useDeleteSavedView, useDocuments, useLookups, useSavedViews } from '../api/hooks'
import type { Classification, DocumentFilter, DocumentListItem, DocumentStatus, Provenance } from '../api/types'
import { EmptyState } from '../components/EmptyState'
import { Highlight } from '../components/Highlight'
import { StatusChip } from '../components/StatusChip'
import { TypeChip } from '../components/TypeChip'
import { formatDate } from '../i18n/format'
import { currentLang } from '../i18n'
import { useDebounced, useMediaQuery } from '../lib/hooks'

const PAGE_SIZE = 25
type Sort = 'documentDate_desc' | 'documentDate_asc' | 'reference_asc'
const FILTER_KEYS = ['q', 'departmentId', 'typeId', 'status', 'classification', 'provenance', 'dateFrom', 'dateTo', 'tag'] as const
type FilterKey = (typeof FILTER_KEYS)[number]
type Filters = Partial<Record<FilterKey, string>>
const STATUSES: DocumentStatus[] = ['Draft', 'Registered', 'Cancelled']
const CLASSIFICATIONS: Classification[] = ['GeneralInternal', 'DepartmentRestricted', 'Confidential', 'HighlyRestricted']
const PROVENANCES: Provenance[] = ['Registered', 'Imported']

/** Only known keys with non-empty string values survive; a saved query may come from an older client. */
function cleanFilters(raw: Record<string, unknown>): Filters {
  const out: Filters = {}
  for (const k of FILTER_KEYS) { const v = raw[k]; if (typeof v === 'string' && v.trim()) out[k] = v.trim() }
  return out
}
const sameFilters = (a: Filters, b: Filters) => FILTER_KEYS.every((k) => (a[k] ?? '') === (b[k] ?? ''))

function SortTh({ label, state, onClick }: { label: string; state: 'ascending' | 'descending' | 'none'; onClick: () => void }) {
  const { t } = useTranslation()
  return (
    <th scope="col" aria-sort={state}>
      <button type="button" className="sortbtn" onClick={onClick} aria-label={t('register.sortBy', { column: label })}>
        {label}<span aria-hidden="true">{state === 'ascending' ? ' ↑' : state === 'descending' ? ' ↓' : ''}</span>
      </button>
    </th>
  )
}

function DateCell({ iso }: { iso: string | null }) {
  const { t } = useTranslation()
  return iso ? <>{formatDate(iso, currentLang())}</> : <em>{t('common.unknown')}</em>
}

function Excerpt({ d, term }: { d: DocumentListItem; term?: string }) {
  if (!d.excerpt) return null
  return <span className="excerpt"><Highlight text={d.excerpt} term={term} /></span>
}

export default function RegisterPage() {
  const { t, i18n } = useTranslation()
  const th = i18n.language === 'th'
  const wide = useMediaQuery('(min-width: 768px)')
  const [filters, setFilters] = useState<Filters>({})
  const [qText, setQText] = useState('')
  const [tagText, setTagText] = useState('')
  const [page, setPage] = useState(1)
  const [naming, setNaming] = useState(false)
  const [viewName, setViewName] = useState('')
  const [confirmId, setConfirmId] = useState<string | null>(null)
  const [sort, setSort] = useState<Sort>('documentDate_desc')
  const [filtersOpen, setFiltersOpen] = useState(false)

  const dq = useDebounced(qText, 300)
  const dtag = useDebounced(tagText, 300)
  useEffect(() => {
    setFilters((f) => ((f.q ?? '') === dq.trim() && (f.tag ?? '') === dtag.trim() ? f : cleanFilters({ ...f, q: dq, tag: dtag })))
    setPage(1)
  }, [dq, dtag])

  const lookups = useLookups()
  const views = useSavedViews()
  const createView = useCreateSavedView()
  const deleteView = useDeleteSavedView()
  const query: DocumentFilter = useMemo(() => ({ ...filters, page, pageSize: PAGE_SIZE, sort }) as DocumentFilter, [filters, page, sort])
  const { data, isPending, isError, refetch } = useDocuments(query)

  const set = (k: FilterKey, v: string) => { setFilters((f) => cleanFilters({ ...f, [k]: v })); setPage(1) }
  const changeSort = (next: Sort) => { setSort(next); setPage(1) }
  const apply = (f: Filters) => { setFilters(f); setQText(f.q ?? ''); setTagText(f.tag ?? ''); setPage(1) }
  const activeCount = FILTER_KEYS.filter((k) => k !== 'q' && filters[k]).length
  const hasFilters = FILTER_KEYS.some((k) => filters[k])
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1
  const from = data && data.items.length ? (data.page - 1) * data.pageSize + 1 : 0
  const to = data ? from + data.items.length - 1 : 0

  function saveView(e: FormEvent) {
    e.preventDefault()
    const name = viewName.trim()
    if (!name) return
    createView.mutate({ name, query: cleanFilters({ ...filters, q: qText, tag: tagText }) }, { onSuccess: () => { setNaming(false); setViewName('') } })
  }

  const select = (key: FilterKey, label: string, options: { value: string; label: string }[]) => (
    <label className="filter">
      <span>{label}</span>
      <select value={filters[key] ?? ''} onChange={(e) => set(key, e.target.value)}>
        <option value="">{t('register.any')}</option>
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </select>
    </label>
  )

  return (
    <>
      <header className="page-head page-head-row">
        <div>
          <h1>{t('register.title')}</h1>
          <p>{t('register.subtitle')}</p>
        </div>
        <Link className="btn btn-primary" to="/register/new"><Plus aria-hidden="true" size={18} />{t('actions.registerDocument')}</Link>
      </header>

      <form role="search" className="searchbar" onSubmit={(e) => e.preventDefault()}>
        <Search aria-hidden="true" size={20} />
        <input type="search" aria-label={t('register.searchLabel')} placeholder={t('register.searchPlaceholder')} value={qText}
          maxLength={200} onChange={(e) => setQText(e.target.value)} />
      </form>

      <section aria-label={t('register.savedViews')} className="chips">
        <span className="muted">{t('register.savedViews')}</span>
        <button type="button" className="chipbtn" aria-pressed={!hasFilters} onClick={() => apply({})}>{t('register.allAccessible')}</button>
        {views.data?.map((v) => {
          const q = cleanFilters(v.query)
          if (confirmId === v.id) return (
            <span key={v.id} className="chipgroup confirm" role="group" aria-label={t('register.confirmDelete', { name: v.name })}>
              <span>{t('register.confirmDelete', { name: v.name })}</span>
              <button type="button" className="btn btn-primary" autoFocus onClick={() => { deleteView.mutate(v.id); setConfirmId(null) }}>{t('register.confirmYes')}</button>
              <button type="button" className="btn btn-secondary" onClick={() => setConfirmId(null)}>{t('common.cancel')}</button>
            </span>
          )
          return (
            <span key={v.id} className="chipgroup">
              <button type="button" className="chipbtn" aria-pressed={sameFilters(q, cleanFilters({ ...filters, q: qText, tag: tagText }))} onClick={() => apply(q)}>{v.name}</button>
              <button type="button" className="chipx" aria-label={t('register.deleteView', { name: v.name })} onClick={() => setConfirmId(v.id)}><X aria-hidden="true" size={14} /></button>
            </span>
          )
        })}
        {!naming && <button type="button" className="chipbtn chipbtn-add" onClick={() => setNaming(true)}><Plus aria-hidden="true" size={14} />{t('register.saveView')}</button>}
      </section>
      {naming && (
        <form className="inline-form" onSubmit={saveView}>
          <label className="filter">
            <span>{t('register.viewName')}</span>
            <input value={viewName} maxLength={60} autoFocus onChange={(e) => setViewName(e.target.value)} />
          </label>
          <button type="submit" className="btn btn-primary" disabled={!viewName.trim() || createView.isPending}>{t('register.saveViewConfirm')}</button>
          <button type="button" className="btn btn-secondary" onClick={() => { setNaming(false); setViewName('') }}>{t('common.cancel')}</button>
          {createView.isError && <span role="alert" className="field-error">{t('register.saveViewFailed')}</span>}
        </form>
      )}

      {!wide && (
        <button type="button" className="btn btn-secondary filters-toggle" aria-expanded={filtersOpen} aria-controls="register-filters" onClick={() => setFiltersOpen(!filtersOpen)}>
          <SlidersHorizontal aria-hidden="true" size={18} />{t('register.filtersToggle', { count: activeCount })}
        </button>
      )}
      <section id="register-filters" aria-label={t('register.filters')} className="filters" hidden={!wide && !filtersOpen}>
        {select('departmentId', t('register.department'), (lookups.data?.departments ?? []).map((d) => ({ value: d.id, label: th ? d.nameTh : d.nameEn })))}
        {select('typeId', t('register.type'), (lookups.data?.types ?? []).map((d) => ({ value: d.id, label: th ? d.nameTh : d.nameEn })))}
        {select('status', t('register.status'), STATUSES.map((s) => ({ value: s, label: t(`status.${s}`) })))}
        {select('classification', t('register.classification'), CLASSIFICATIONS.map((s) => ({ value: s, label: t(`classification.${s}`) })))}
        {select('provenance', t('register.provenance'), PROVENANCES.map((s) => ({ value: s, label: t(`provenance.${s}`) })))}
        <label className="filter"><span>{t('register.dateFrom')}</span>
          <input type="date" value={filters.dateFrom ?? ''} max={filters.dateTo || undefined} onChange={(e) => set('dateFrom', e.target.value)} /></label>
        <label className="filter"><span>{t('register.dateTo')}</span>
          <input type="date" value={filters.dateTo ?? ''} min={filters.dateFrom || undefined} onChange={(e) => set('dateTo', e.target.value)} /></label>
        <label className="filter"><span>{t('register.tag')}</span>
          <input value={tagText} maxLength={40} onChange={(e) => setTagText(e.target.value)} /></label>
      </section>

      {isPending && <p role="status">{t('common.loading')}</p>}
      {isError && (
        <div className="banner banner-error" role="alert">
          {t('common.error')} <button type="button" className="btn btn-secondary" onClick={() => void refetch()}>{t('common.retry')}</button>
        </div>
      )}
      {data && (data.total === 0
        ? <section className="panel"><EmptyState icon={SearchX} title={t('register.emptyTitle')} body={t(hasFilters ? 'register.emptyFiltered' : 'register.emptyBody')} /></section>
        : (
          <>
            {wide ? (
              <div className="table-wrap panel">
                <table className="register-table">
                  <thead>
                    <tr>
                      <SortTh label={t('register.col.reference')} state={sort === 'reference_asc' ? 'ascending' : 'none'} onClick={() => changeSort('reference_asc')} />
                      <th scope="col">{t('register.col.title')}</th><th scope="col">{t('register.col.type')}</th>
                      <th scope="col">{t('register.col.department')}</th>
                      <SortTh label={t('register.col.documentDate')} state={sort === 'documentDate_asc' ? 'ascending' : sort === 'documentDate_desc' ? 'descending' : 'none'}
                        onClick={() => changeSort(sort === 'documentDate_desc' ? 'documentDate_asc' : 'documentDate_desc')} />
                      <th scope="col">{t('register.col.status')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.items.map((d) => (
                      <tr key={d.id}>
                        <td className="ref">{d.reference}</td>
                        <td>
                          <Link className="row-title" to={`/documents/${d.id}`}>{d.title}</Link>
                          {d.provenance === 'Imported' && <span className="chip chip-type imported">{t('provenance.Imported')}</span>}
                          <Excerpt d={d} term={filters.q} />
                        </td>
                        <td><TypeChip label={th ? d.typeNameTh : d.typeNameEn} /></td>
                        <td>{th ? d.departmentNameTh : d.departmentNameEn}</td>
                        <td className="num"><DateCell iso={d.documentDate} /></td>
                        <td><StatusChip status={d.status} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <ul className="cards">
                {data.items.map((d) => (
                  <li key={d.id} className="card">
                    <div className="row-meta">
                      <TypeChip label={th ? d.typeNameTh : d.typeNameEn} />
                      <span className="ref">{d.reference}</span>
                      <StatusChip status={d.status} />
                      {d.provenance === 'Imported' && <span className="chip chip-type imported">{t('provenance.Imported')}</span>}
                    </div>
                    <Link className="row-title" to={`/documents/${d.id}`}>{d.title}</Link>
                    <Excerpt d={d} term={filters.q} />
                    <span className="muted">{th ? d.departmentNameTh : d.departmentNameEn} · <DateCell iso={d.documentDate} /></span>
                  </li>
                ))}
              </ul>
            )}
            <nav className="pager" aria-label={t('common.paging')}>
              <button type="button" className="btn btn-secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('common.previous')}</button>
              <span className="muted" role="status">{t('register.showing', { from, to, total: data.total })}</span>
              <button type="button" className="btn btn-secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('common.next')}</button>
            </nav>
          </>
        ))}
    </>
  )
}
