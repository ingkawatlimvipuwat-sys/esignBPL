import { Navigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useDocumentByReference } from '../api/hooks'
import NotFoundPage from './NotFoundPage'

/** Target of the cover-sheet QR code: resolves the reference through the normal access check, else the standard not-found page. */
export default function ReferencePage() {
  const { reference = '' } = useParams()
  const { t } = useTranslation()
  const q = useDocumentByReference(reference)
  if (q.isPending) return <p role="status">{t('reference.opening')}</p>
  if (q.isError) return <NotFoundPage />
  return <Navigate to={`/documents/${q.data.id}`} replace />
}
