import { useQueryClient } from '@tanstack/react-query'
import { clearXsrf } from '../api/client'

/** After a dev user switch: drop the XSRF token and every cached query, then reload the app root. */
export function useUserSwitched() {
  const qc = useQueryClient()
  return () => { clearXsrf(); qc.clear(); window.location.assign('/') }
}
