import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, newIdempotencyKey } from './client'
import type {
  AccessAdded, AccessView, ActionsResponse, ActivityItem, AddAccessRequest, ConfirmRequest, ConfirmedDocument, CreatedDocument, Decided, Department,
  AddSignerRequest, DocumentDetail, DocumentFilter, PhysicalView, SignerDto, VerifyRequest, CreatedVersion, DocumentPage, DocumentTypeDto, EffectiveViewers, ExclusionRequestDto, Me, MyRequestsPage, Principal, RegisterDocumentRequest, SavedViewDto,
} from './types'

export const keys = {
  me: ['me'] as const,
  documents: (f: DocumentFilter) => ['documents', f] as const,
  document: (id: string) => ['document', id] as const,
  activity: (id: string) => ['document', id, 'activity'] as const,
  access: (id: string) => ['document', id, 'access'] as const,
  effective: (id: string) => ['document', id, 'effective'] as const,
  exclusionRequests: (id: string) => ['document', id, 'exclusion-requests'] as const,
  signers: (id: string) => ['document', id, 'signers'] as const,
  physical: (id: string) => ['document', id, 'physical'] as const,
  myActions: ['my', 'actions'] as const,
  myRequests: ['my', 'requests'] as const,
  lookups: ['lookups'] as const,
  savedViews: ['saved-views'] as const,
}

function qs(f: object): string {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(f)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v))
  const s = p.toString()
  return s ? `?${s}` : ''
}

export const useMe = () => useQuery({ queryKey: keys.me, queryFn: () => api<Me>('/me'), retry: false })
export const useDocuments = (filter: DocumentFilter) =>
  useQuery({ queryKey: keys.documents(filter), queryFn: () => api<DocumentPage>(`/documents${qs(filter)}`), placeholderData: keepPreviousData })
export const useDocument = (id: string) => useQuery({
  queryKey: keys.document(id), queryFn: () => api<DocumentDetail>(`/documents/${id}`), retry: false,
  // While the final PDF is being made, look again every few seconds so "Completed" appears by itself.
  refetchInterval: (q) => (q.state.data?.status === 'Finalising' ? 3000 : false),
})
export const useActivity = (id: string) => useQuery({ queryKey: keys.activity(id), queryFn: () => api<ActivityItem[]>(`/documents/${id}/activity`) })
export const useAccess = (id: string) => useQuery({ queryKey: keys.access(id), queryFn: () => api<AccessView>(`/documents/${id}/access`) })
export const useEffectiveViewers = (id: string, enabled: boolean) =>
  useQuery({ queryKey: keys.effective(id), queryFn: () => api<EffectiveViewers>(`/documents/${id}/access/effective`), enabled })
export const useExclusionRequests = (id: string, enabled: boolean) =>
  useQuery({ queryKey: keys.exclusionRequests(id), queryFn: () => api<ExclusionRequestDto[]>(`/documents/${id}/exclusion-requests`), enabled })
export const useMyActions = (enabled = true) => useQuery({ queryKey: keys.myActions, queryFn: () => api<ActionsResponse>('/my/actions'), enabled })
/** status: notFinished (Draft) | finished (Registered or Cancelled) | omitted for all. Counts per bucket come with every page. */
export const useMyRequests = (status: 'notFinished' | 'finished' | undefined, page = 1, pageSize = 25) =>
  useQuery({
    queryKey: [...keys.myRequests, status ?? 'all', page, pageSize],
    queryFn: () => api<MyRequestsPage>(`/my/requests${qs({ status, page, pageSize })}`),
    placeholderData: keepPreviousData,
  })

/** Active departments and document types for registration forms. */
export function useLookups() {
  return useQuery({
    queryKey: keys.lookups,
    queryFn: async () => {
      const [departments, types] = await Promise.all([
        api<Department[]>('/departments?activeOnly=true'),
        api<DocumentTypeDto[]>('/document-types?activeOnly=true'),
      ])
      return { departments, types }
    },
    staleTime: 5 * 60_000,
  })
}

export function useRegisterDocument() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ metadata, file, idempotencyKey }: { metadata: RegisterDocumentRequest; file: File; idempotencyKey?: string }) => {
      const form = new FormData()
      form.set('metadata', JSON.stringify(metadata))
      form.set('file', file)
      return api<CreatedDocument>('/documents', { method: 'POST', body: form, headers: { 'Idempotency-Key': idempotencyKey ?? newIdempotencyKey() } })
    },
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['documents'] }); void qc.invalidateQueries({ queryKey: keys.myRequests }) },
  })
}

export function useConfirmDocument(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: ConfirmRequest) => api<ConfirmedDocument>(`/documents/${id}/confirm`, { method: 'POST', body: JSON.stringify(body) }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: keys.document(id) })
      void qc.invalidateQueries({ queryKey: keys.myActions })
      void qc.invalidateQueries({ queryKey: keys.myRequests })
      void qc.invalidateQueries({ queryKey: ['documents'] })
    },
  })
}

export function useAddAccess(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: AddAccessRequest) => api<AccessAdded>(`/documents/${id}/access`, { method: 'POST', body: JSON.stringify(body) }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: keys.access(id) }); void qc.invalidateQueries({ queryKey: keys.effective(id) }); void qc.invalidateQueries({ queryKey: keys.activity(id) }) },
  })
}

export function useRevokeAccess(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (entryId: string) => api<void>(`/documents/${id}/access/${entryId}`, { method: 'DELETE' }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: keys.access(id) }); void qc.invalidateQueries({ queryKey: keys.effective(id) }); void qc.invalidateQueries({ queryKey: keys.activity(id) }) },
  })
}

export function useRequestExclusion(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { targetUserId: string; reason: string }) => api<{ id: string }>(`/documents/${id}/exclusion-requests`, { method: 'POST', body: JSON.stringify(body) }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: keys.exclusionRequests(id) }); void qc.invalidateQueries({ queryKey: keys.myActions }) },
  })
}

export function useDecideExclusionRequest(documentId: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ requestId, apply, note }: { requestId: string; apply: boolean; note?: string }) =>
      api<Decided>(`/exclusion-requests/${requestId}/${apply ? 'apply' : 'decline'}`, { method: 'POST', body: JSON.stringify(apply ? {} : { note }) }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: keys.exclusionRequests(documentId) })
      void qc.invalidateQueries({ queryKey: keys.access(documentId) })
      void qc.invalidateQueries({ queryKey: keys.myActions })
    },
  })
}

export const useSavedViews = () => useQuery({ queryKey: keys.savedViews, queryFn: () => api<SavedViewDto[]>('/saved-views') })

export function useCreateSavedView() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { name: string; query: Record<string, unknown> }) => api<SavedViewDto>('/saved-views', { method: 'POST', body: JSON.stringify(body) }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: keys.savedViews }) },
  })
}

export function useDeleteSavedView() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api<void>(`/saved-views/${id}`, { method: 'DELETE' }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: keys.savedViews }) },
  })
}

/** Adds a version; the caller owns the Idempotency-Key (one per file choice, reused on retry). */
export function useAddVersion(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ file, idempotencyKey }: { file: File; idempotencyKey: string }) => {
      const form = new FormData()
      form.set('file', file)
      return api<CreatedVersion>(`/documents/${id}/versions`, { method: 'POST', body: form, headers: { 'Idempotency-Key': idempotencyKey } })
    },
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: keys.document(id) })
      void qc.invalidateQueries({ queryKey: keys.activity(id) })
    },
  })
}

export function usePrincipals(q: string) {
  return useQuery({
    queryKey: ['principals', q],
    queryFn: () => api<Principal[]>(`/principals?q=${encodeURIComponent(q)}`),
    enabled: q.trim().length >= 2,
    staleTime: 30_000,
  })
}

// ---- Stage 2: paper signing ----

export const useSigners = (id: string) => useQuery({ queryKey: keys.signers(id), queryFn: () => api<SignerDto[]>(`/documents/${id}/expected-signatories`) })
export const usePhysical = (id: string, enabled = true) =>
  useQuery({ queryKey: keys.physical(id), queryFn: () => api<PhysicalView>(`/documents/${id}/physical`), enabled })

/** Everything that changes after a paper-signing step: the document, its history, signers, paper record and work lists. */
function usePaperInvalidate(id: string) {
  const qc = useQueryClient()
  return () => {
    void qc.invalidateQueries({ queryKey: ['document', id] })
    void qc.invalidateQueries({ queryKey: keys.myActions })
    void qc.invalidateQueries({ queryKey: keys.myRequests })
    void qc.invalidateQueries({ queryKey: ['documents'] })
  }
}

export function useAddSigner(id: string) {
  const done = usePaperInvalidate(id)
  return useMutation({ mutationFn: (body: AddSignerRequest) => api<{ id: string }>(`/documents/${id}/expected-signatories`, { method: 'POST', body: JSON.stringify(body) }), onSuccess: done })
}

export function useRemoveSigner(id: string) {
  const done = usePaperInvalidate(id)
  return useMutation({ mutationFn: (signerId: string) => api<void>(`/documents/${id}/expected-signatories/${signerId}`, { method: 'DELETE' }), onSuccess: done })
}

export function useSubmitScan(id: string) {
  const done = usePaperInvalidate(id)
  return useMutation({
    mutationFn: ({ file, expectedVersion, idempotencyKey }: { file: File; expectedVersion: number; idempotencyKey: string }) => {
      const form = new FormData()
      form.set('file', file)
      form.set('expectedVersion', String(expectedVersion))
      return api<{ submissionId: string; scanFileId: string }>(`/documents/${id}/signed-scans`, { method: 'POST', body: form, headers: { 'Idempotency-Key': idempotencyKey } })
    },
    onSuccess: done,
  })
}

export function useVerify(id: string) {
  const done = usePaperInvalidate(id)
  return useMutation({ mutationFn: (body: VerifyRequest) => api<{ verificationId: string }>(`/documents/${id}/verifications`, { method: 'POST', body: JSON.stringify(body) }), onSuccess: done })
}

export function useRecordCustody(id: string) {
  const done = usePaperInvalidate(id)
  return useMutation({ mutationFn: (body: { custodian: string; location: string }) => api<unknown>(`/documents/${id}/custody`, { method: 'POST', body: JSON.stringify(body) }), onSuccess: done })
}

export const useDocumentByReference = (reference: string) =>
  useQuery({ queryKey: ['by-reference', reference], queryFn: () => api<{ id: string }>(`/documents/by-reference/${encodeURIComponent(reference)}`), retry: false })
