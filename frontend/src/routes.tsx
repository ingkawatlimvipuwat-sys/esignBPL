import { Route, Routes } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { Me } from './api/types'
import AccountPage from './pages/AccountPage'
import MyActionsPage from './pages/MyActionsPage'
import MyRequestsPage from './pages/MyRequestsPage'
import NotFoundPage from './pages/NotFoundPage'
import RegisterDocumentPage from './pages/RegisterDocumentPage'
import RegisterPage from './pages/RegisterPage'

// Placeholder until Task 22 supplies the register, document detail and admin screens.
function Pending({ titleKey }: { titleKey: string }) {
  const { t } = useTranslation()
  return <header className="page-head"><h1>{t(titleKey)}</h1><p>{t('notFound.comingSoon')}</p></header>
}

export function AppRoutes({ me }: { me: Me }) {
  return (
    <Routes>
      <Route path="/" element={<MyActionsPage />} />
      <Route path="/requests" element={<MyRequestsPage />} />
      <Route path="/account" element={<AccountPage me={me} />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route path="/register/new" element={<RegisterDocumentPage />} />
      <Route path="/documents/:id" element={<Pending titleKey="nav.register" />} />
      <Route path="/admin/*" element={<Pending titleKey="nav.admin" />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
