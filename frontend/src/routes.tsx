import { Route, Routes } from 'react-router-dom'
import type { Me } from './api/types'
import AdminPage from './pages/AdminPage'
import AccountPage from './pages/AccountPage'
import DocumentDetailPage from './pages/DocumentDetailPage'
import MyActionsPage from './pages/MyActionsPage'
import MyRequestsPage from './pages/MyRequestsPage'
import NotFoundPage from './pages/NotFoundPage'
import RegisterDocumentPage from './pages/RegisterDocumentPage'
import RegisterPage from './pages/RegisterPage'

export function AppRoutes({ me }: { me: Me }) {
  return (
    <Routes>
      <Route path="/" element={<MyActionsPage />} />
      <Route path="/requests" element={<MyRequestsPage />} />
      <Route path="/account" element={<AccountPage me={me} />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route path="/register/new" element={<RegisterDocumentPage />} />
      <Route path="/documents/:id" element={<DocumentDetailPage />} />
      <Route path="/admin/*" element={<AdminPage me={me} />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
