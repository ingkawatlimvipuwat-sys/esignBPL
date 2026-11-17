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
import CoverSheetPage from './pages/CoverSheetPage'
import ReferencePage from './pages/ReferencePage'
import VerifyScanPage from './pages/VerifyScanPage'
import SignPage from './pages/SignPage'

export function AppRoutes({ me }: { me: Me }) {
  return (
    <Routes>
      <Route path="/" element={<MyActionsPage />} />
      <Route path="/requests" element={<MyRequestsPage />} />
      <Route path="/account" element={<AccountPage me={me} />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route path="/register/new" element={<RegisterDocumentPage />} />
      <Route path="/documents/:id" element={<DocumentDetailPage />} />
      <Route path="/documents/:id/verify" element={<VerifyScanPage />} />
      <Route path="/documents/:id/sign" element={<SignPage />} />
      <Route path="/documents/:id/cover-sheet" element={<CoverSheetPage />} />
      <Route path="/r/:reference" element={<ReferencePage />} />
      <Route path="/admin/*" element={<AdminPage me={me} />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
