import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './client'
import { keys } from './hooks'
import type { EvidenceList, FieldBox, PutRouteRequest, RouteView, SignRequest, SignedDto, StoredSignatureDto, Strokes } from './types'

// Stage 3: signing route, signing, saved signature.
export const routeKey = (id: string) => ['document', id, 'route'] as const
export const evidenceKey = (id: string) => ['document', id, 'signatures'] as const
export const storedSignatureKey = ['me', 'signature'] as const

export const useRoute = (id: string, enabled = true) =>
  useQuery({ queryKey: routeKey(id), queryFn: () => api<RouteView>(`/documents/${id}/route`), enabled, retry: false })
export const useEvidence = (id: string, enabled = true) =>
  useQuery({ queryKey: evidenceKey(id), queryFn: () => api<EvidenceList>(`/documents/${id}/signatures`), enabled })
export const useIntentTexts = () => useQuery({ queryKey: ['signing', 'intent'], queryFn: () => api<Record<string, string>>('/signing/intent'), staleTime: Infinity })

/** Everything that changes after a route or signing step. */
export function useSigningInvalidate(id: string) {
  const qc = useQueryClient()
  return () => {
    void qc.invalidateQueries({ queryKey: ['document', id] })
    void qc.invalidateQueries({ queryKey: keys.myActions })
    void qc.invalidateQueries({ queryKey: keys.myRequests })
    void qc.invalidateQueries({ queryKey: ['documents'] })
  }
}

function useRoutePost<TBody>(id: string, path: (b: TBody) => string, method: 'POST' | 'PUT' = 'POST') {
  const done = useSigningInvalidate(id)
  // Errors refresh too: after a 409 the screen must show what the route looks like now.
  return useMutation({ mutationFn: (body: TBody) => api<unknown>(`/documents/${id}/${path(body)}`, { method, body: JSON.stringify(body) }), onSettled: done })
}

export const usePutRoute = (id: string) => useRoutePost<PutRouteRequest>(id, () => 'route', 'PUT')
export const usePlaceField = (id: string) => useRoutePost<FieldBox & { assignmentId: string; expectedVersion: number }>(id, (b) => `route/assignments/${b.assignmentId}/field`, 'PUT')
export const useAddAssignment = (id: string) => useRoutePost<{ userId: string; stageId?: string; required: boolean; expectedVersion: number }>(id, () => 'route/assignments')
export const useReplaceSigner = (id: string) => useRoutePost<{ assignmentId: string; userId: string; reason: string; expectedVersion: number }>(id, (b) => `route/assignments/${b.assignmentId}/replace`)
export const useRemoveAssignment = (id: string) => useRoutePost<{ assignmentId: string; reason: string; expectedVersion: number }>(id, (b) => `route/assignments/${b.assignmentId}/remove`)
export const useReleaseStage = (id: string) => useRoutePost<{ stageId: string; expectedVersion: number }>(id, (b) => `route/stages/${b.stageId}/release`)
export const useFinaliseRoute = (id: string) => useRoutePost<{ isFinal: boolean; expectedVersion: number }>(id, () => 'route/finalise')
export const useNewRevision = (id: string) => useRoutePost<{ signers: { userId: string; required: boolean }[] }>(id, () => 'route/revisions')
export const useReturnDocument = (id: string) => useRoutePost<{ reason: string }>(id, () => 'return')
export const useRejectDocument = (id: string) => useRoutePost<{ reason: string }>(id, () => 'reject')
export const useResumeDocument = (id: string) => useRoutePost<Record<string, never>>(id, () => 'resume')
export const useHandOver = (id: string) => useRoutePost<{ assignmentId: string; userId: string; reason: string }>(id, (b) => `route/assignments/${b.assignmentId}/hand-over`)

/** The caller owns the Idempotency-Key: one per signing attempt, reused on every retry of that attempt. */
export function useSign(id: string) {
  const done = useSigningInvalidate(id)
  return useMutation({
    mutationFn: ({ body, idempotencyKey }: { body: SignRequest; idempotencyKey: string }) =>
      api<SignedDto>(`/documents/${id}/signatures`, { method: 'POST', body: JSON.stringify(body), headers: { 'Idempotency-Key': idempotencyKey } }),
    onSettled: done,
    retry: false,
  })
}

export const useStoredSignature = () => useQuery({ queryKey: storedSignatureKey, queryFn: () => api<StoredSignatureDto>('/me/signature') })
export function useSaveStoredSignature() {
  const qc = useQueryClient()
  return useMutation({ mutationFn: (strokes: Strokes) => api<void>('/me/signature', { method: 'PUT', body: JSON.stringify({ strokes }) }), onSuccess: () => qc.invalidateQueries({ queryKey: storedSignatureKey }) })
}
export function useDeleteStoredSignature() {
  const qc = useQueryClient()
  return useMutation({ mutationFn: () => api<void>('/me/signature', { method: 'DELETE' }), onSuccess: () => qc.invalidateQueries({ queryKey: storedSignatureKey }) })
}

/** Development stand-in for "sign in again at the company identity provider" [IT1]. */
export const devReauth = () => api<void>('/dev/reauth', { method: 'POST', body: '{}' })
