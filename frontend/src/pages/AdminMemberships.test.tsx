import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { Me } from '../api/types'
import { MembershipsSection } from './admin/MembershipsSection'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const me: Me = { id: 'a', displayName: 'Nok', capabilities: [], adminDepartmentIds: ['d1'], memberDepartmentIds: ['d1'] }
let posted: unknown[]

beforeEach(async () => {
  await i18n.changeLanguage('en'); posted = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    if (u.pathname.endsWith('/antiforgery')) return json({ token: 'x' })
    if (u.pathname.endsWith('/departments')) return json([{ id: 'd1', code: 'FIN', nameEn: 'Finance', nameTh: 'การเงิน', isActive: true }, { id: 'd2', code: 'LEG', nameEn: 'Legal', nameTh: 'กฎหมาย', isActive: true }])
    if (u.pathname.endsWith('/document-types')) return json([])
    if (u.pathname.endsWith('/principals')) return json(u.searchParams.get('q') === 'Kri' ? [{ id: 'u1', kind: 'User', displayName: 'Krit W.', key: null }] : [{ id: 'r1', kind: 'Role', displayName: 'Employee', key: 'employee' }])
    if (u.pathname.endsWith('/admin/memberships') && init?.method === 'POST') { posted.push(JSON.parse(init.body as string)); return json({ id: 'm' }, 201) }
    if (u.pathname.endsWith('/admin/memberships')) return json([])
    return json({})
  }))
})
afterEach(() => vi.unstubAllGlobals())

describe('MembershipsSection (department admin)', () => {
  it('sends the single displayed department when adding a membership', async () => {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MembershipsSection me={me} records={false} /></QueryClientProvider>)
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText('Search for a person'), 'Kri')
    await user.click(await screen.findByRole('button', { name: /Krit W\./ }, { timeout: 2000 }))
    await user.type(await screen.findByLabelText('Search for a role'), 'Emp')
    await user.click(await screen.findByRole('button', { name: /Employee/ }, { timeout: 2000 }))
    await screen.findByRole('option', { name: 'Finance' })
    await user.click(screen.getByRole('button', { name: 'Add membership' }))
    await vi.waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0]).toEqual({ userId: 'u1', roleId: 'r1', departmentId: 'd1' })
  })
})
