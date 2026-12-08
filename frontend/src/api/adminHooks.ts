import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './client'
import type { AdminAuditPage, AdminDepartment, AdminDocumentType, AdminMembership, AdminRole, AdminUser } from './types'

const k = {
  types: ['admin', 'types'] as const,
  roles: ['admin', 'roles'] as const,
  departments: ['admin', 'departments'] as const,
  memberships: (userId: string | undefined, departmentId?: string) => ['admin', 'memberships', userId ?? '', departmentId ?? ''] as const,
  users: (q: string, page: number) => ['admin', 'users', q, page] as const,
  audit: (page: number) => ['admin', 'audit', page] as const,
}
const put = (body: unknown) => ({ method: 'PUT', body: JSON.stringify(body) })
const post = (body: unknown) => ({ method: 'POST', body: JSON.stringify(body) })

export const useAdminTypes = () => useQuery({ queryKey: k.types, queryFn: () => api<AdminDocumentType[]>('/admin/document-types') })
export const useAdminRoles = (enabled = true) => useQuery({ queryKey: k.roles, queryFn: () => api<AdminRole[]>('/admin/roles'), enabled })
export const useAdminDepartments = (enabled = true) => useQuery({ queryKey: k.departments, queryFn: () => api<AdminDepartment[]>('/admin/departments'), enabled })
export const useAdminMemberships = (userId: string | undefined, enabled = true) =>
  useQuery({ queryKey: k.memberships(userId), queryFn: () => api<AdminMembership[]>(`/admin/memberships${userId ? `?userId=${userId}` : ''}`), enabled: enabled && !!userId })
export const useAdminUsers = (q: string, page: number) =>
  useQuery({ queryKey: k.users(q, page), queryFn: () => api<AdminUser[]>(`/admin/users?q=${encodeURIComponent(q)}&page=${page}`) })
export const useAdminAudit = (page: number) =>
  useQuery({ queryKey: k.audit(page), queryFn: () => api<AdminAuditPage>(`/admin/audit?page=${page}&pageSize=25`) })

function useAdminMutation<V, R = unknown>(fn: (v: V) => Promise<R>, invalidate: (readonly unknown[])[]) {
  const qc = useQueryClient()
  return useMutation({ mutationFn: fn, onSuccess: () => { for (const key of invalidate) void qc.invalidateQueries({ queryKey: key }) } })
}

export type TypeBody = Pick<AdminDocumentType, 'nameEn' | 'nameTh' | 'electronicSigningEligible' | 'storedSignatureAllowed' | 'defaultClassification' | 'isActive'>
export const useUpdateType = () =>
  useAdminMutation(({ id, body }: { id: string; body: TypeBody }) => api<AdminDocumentType>(`/admin/document-types/${id}`, put(body)), [k.types, ['admin', 'audit'], ['lookups']])

export const useUpdateRole = () =>
  useAdminMutation(({ id, body }: { id: string; body: { nameEn: string; nameTh: string; isEnabled: boolean } }) => api<AdminRole>(`/admin/roles/${id}`, put(body)), [k.roles, ['admin', 'audit']])

export const useCreateDepartment = () =>
  useAdminMutation((body: { code: string; nameEn: string; nameTh: string }) => api<AdminDepartment>('/admin/departments', post(body)), [k.departments, ['admin', 'audit'], ['lookups']])
export const useUpdateDepartment = () =>
  useAdminMutation(({ id, body }: { id: string; body: { nameEn: string; nameTh: string; isActive: boolean } }) => api<AdminDepartment>(`/admin/departments/${id}`, put(body)), [k.departments, ['admin', 'audit'], ['lookups']])

export const useAddMembership = () =>
  useAdminMutation((body: { userId: string; roleId: string; departmentId: string | null }) => api<{ id: string }>('/admin/memberships', post(body)), [['admin', 'memberships'], k.roles, ['admin', 'users'], ['admin', 'audit']])
export const useRemoveMembership = () =>
  useAdminMutation((id: string) => api<void>(`/admin/memberships/${id}`, { method: 'DELETE' }), [['admin', 'memberships'], k.roles, ['admin', 'users'], ['admin', 'audit']])

export const useSetUserActive = () =>
  useAdminMutation(({ id, isActive }: { id: string; isActive: boolean }) => api<void>(`/admin/users/${id}/active`, put({ isActive })), [['admin', 'users'], ['admin', 'audit']])
