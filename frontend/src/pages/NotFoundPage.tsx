import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'

/** Shown for unknown routes AND for documents that do not exist or are not visible (same page, mirrors the API). */
export default function NotFoundPage() {
  const { t } = useTranslation()
  return (
    <div className="notfound">
      <h1>{t('notFound.title')}</h1>
      <p>{t('notFound.body')}</p>
      <Link className="btn btn-secondary" to="/">{t('notFound.home')}</Link>
    </div>
  )
}
