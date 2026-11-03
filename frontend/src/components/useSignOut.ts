import { useQueryClient } from '@tanstack/react-query'
import { api, clearXsrf } from '../api/client'

/** Ends the server session, then drops the XSRF token and every cached query and reloads the app root. */
export function useSignOut() {
  const qc = useQueryClient()
  return async () => {
    try { await api<void>('/auth/logout', { method: 'POST' }) } catch { /* already signed out: reload anyway */ }
    clearXsrf(); qc.clear(); window.location.assign('/')
  }
}
