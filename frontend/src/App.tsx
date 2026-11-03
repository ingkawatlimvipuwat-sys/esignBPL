import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter, Route, Routes } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useMe, useMyActions } from './api/hooks'
import { ApiError } from './api/client'
import { AccountInactive, SignInPlaceholder, SignInRequired } from './components/AuthGate'
import { AppShell } from './components/AppShell'
import { useUserSwitched } from './components/useUserSwitched'
import { AppRoutes } from './routes'

const queryClient = new QueryClient({ defaultOptions: { queries: { staleTime: 15_000, refetchOnWindowFocus: false } } })

function Shell() {
  const { t } = useTranslation()
  const switched = useUserSwitched()
  const me = useMe()
  const actions = useMyActions(me.isSuccess)
  if (me.isPending) return <p role="status" style={{ padding: 24 }}>{t('common.loading')}</p>
  if (me.isError) {
    const e = me.error
    if (e instanceof ApiError && e.status === 401) return <SignInRequired />
    if (e instanceof ApiError && e.status === 403 && e.type === 'account_inactive') return <AccountInactive />
    return <div className="banner banner-error" role="alert" style={{ margin: 24 }}>{t('common.error')}</div>
  }
  const count = actions.data?.items.length
  return (
    <AppShell me={me.data} actionCount={count || undefined} onUserSwitched={switched}>
      <AppRoutes me={me.data} />
    </AppShell>
  )
}

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <Routes>
          <Route path="/signin" element={<SignInPlaceholder />} />
          <Route path="*" element={<Shell />} />
        </Routes>
      </BrowserRouter>
    </QueryClientProvider>
  )
}
