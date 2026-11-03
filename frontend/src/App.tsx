import { QueryClient, QueryClientProvider, useQueryClient } from '@tanstack/react-query'
import { BrowserRouter } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useMe, useMyActions } from './api/hooks'
import { clearXsrf } from './api/client'
import { AppShell } from './components/AppShell'
import { AppRoutes } from './routes'

const queryClient = new QueryClient({ defaultOptions: { queries: { staleTime: 15_000, refetchOnWindowFocus: false } } })

function Shell() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const me = useMe()
  const actions = useMyActions()
  if (me.isPending) return <p role="status" style={{ padding: 24 }}>{t('common.loading')}</p>
  if (me.isError) return <div className="banner banner-error" role="alert" style={{ margin: 24 }}>{t('common.error')}</div>
  const count = actions.data?.items.length
  return (
    <AppShell me={me.data} actionCount={count || undefined}
      onUserSwitched={() => { clearXsrf(); qc.clear(); window.location.assign('/') }}>
      <AppRoutes />
    </AppShell>
  )
}

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <Shell />
      </BrowserRouter>
    </QueryClientProvider>
  )
}
