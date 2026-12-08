import { Link, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ChevronRight, Printer } from 'lucide-react'
import { ApiError } from '../api/client'
import { useDocument, useSigners } from '../api/hooks'
import { QrCode } from '../components/QrCode'
import { currentLang } from '../i18n'
import { formatDateTime } from '../i18n/format'
import NotFoundPage from './NotFoundPage'

/** Printable cover sheet. The QR code carries only `<origin>/r/<reference>`; it resolves after sign-in, for allowed people only. */
export default function CoverSheetPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const doc = useDocument(id)
  const signers = useSigners(id)
  if (doc.isPending) return <p role="status">{t('common.loading')}</p>
  if (doc.isError) return doc.error instanceof ApiError && (doc.error.status === 404 || doc.error.status === 403) ? <NotFoundPage /> : <div className="banner banner-error" role="alert">{t('common.error')}</div>
  const d = doc.data
  const th = i18n.language === 'th'
  const link = `${window.location.origin}/r/${encodeURIComponent(d.reference)}`

  return (
    <>
      <nav className="focusbar no-print" aria-label={t('form.breadcrumb')}>
        <Link to={`/documents/${d.id}`}>{d.reference}</Link>
        <ChevronRight aria-hidden="true" size={14} />
        <span aria-current="page">{t('cover.title')}</span>
      </nav>
      <div className="doc-actions no-print">
        <button type="button" className="btn btn-primary" onClick={() => window.print()}><Printer aria-hidden="true" size={16} />{t('cover.print')}</button>
      </div>

      <article className="cover-sheet" aria-labelledby="cover-h">
        <header className="cover-head">
          <div>
            <h1 id="cover-h">{t('cover.heading')}</h1>
            <p className="cover-ref">{d.reference}</p>
          </div>
          <QrCode text={link} label={t('cover.reference') + ' ' + d.reference} />
        </header>
        <h2 className="wrap-any">{d.title}</h2>
        <dl className="kvs">
          <div className="kv"><dt>{t('cover.reference')}</dt><dd>{d.reference}</dd></div>
          <div className="kv"><dt>{t('cover.department')}</dt><dd>{th ? d.departmentNameTh : d.departmentNameEn}</dd></div>
        </dl>
        <h3>{t('cover.signers')}</h3>
        <ol className="cover-signers">
          {(signers.data ?? []).map((s) => (
            <li key={s.id}>
              <span>{s.displayName}{s.externalOrganisation ? ` · ${s.externalOrganisation}` : ''}{s.position ? ` · ${s.position}` : ''}</span>
              <span className="sign-line" aria-hidden="true" />
            </li>
          ))}
        </ol>
        <p>{t('cover.instructions')}</p>
        <p className="muted">{t('cover.qrNote')}</p>
        <p className="muted">{t('cover.printed', { when: formatDateTime(new Date().toISOString(), currentLang()) })}</p>
      </article>
    </>
  )
}
