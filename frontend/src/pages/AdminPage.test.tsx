import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { Me } from '../api/types'
import AdminPage from './AdminPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const records: Me = { id: 'r', displayName: 'Records', capabilities: ['RecordsAdministration'], adminDepartmentIds: [], memberDepartmentIds: [] }
const role = { id: 'ro1', key: 'md', nameEn: 'Managing Director', nameTh: 'กรรมการผู้จัดการ', capabilities: ['ViewAllNoExclusions'], isRestricted: true, isEnabled: true, memberCount: 1 }

beforeEach(async () => {
  await i18n.changeLanguage('en')
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    if (u.pathname.endsWith('/antiforgery')) return json({ token: 'x' })
    if (u.pathname.endsWith('/admin/document-types')) return json([])
    if (u.pathname.endsWith('/admin/roles') && init?.method === 'PUT') return json({ type: 'restricted_role', title: 'no' }, 403)
    if (u.pathname.includes('/admin/roles/') && init?.method === 'PUT') return json({ type: 'restricted_role', title: 'no' }, 403)
    if (u.pathname.endsWith('/admin/roles')) return json([role])
    if (u.pathname.endsWith('/admin/departments')) return json([])
    return json({})
  }))
})
afterEach(() => vi.unstubAllGlobals())

const wrap = (me: Me) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter><AdminPage me={me} /></MemoryRouter></QueryClientProvider>)

describe('AdminPage', () => {
  it('shows the restricted-role message when a role change is refused', async () => {
    wrap(records)
    const user = userEvent.setup()
    await user.click(await screen.findByRole('tab', { name: /roles & departments/i }))
    expect(await screen.findByText(/restricted · audited/i)).toBeInTheDocument()
    await user.click(await screen.findByRole('switch', { name: /Managing Director is enabled/i }))
    expect(await screen.findByText(/may assign restricted roles/i)).toBeInTheDocument()
  })

  it('shows only memberships to a department administrator and nothing to others', () => {
    const { unmount } = wrap({ ...records, capabilities: [], adminDepartmentIds: ['d1'] })
    expect(screen.queryByRole('tab')).toBeNull()
    expect(screen.getByRole('heading', { name: 'Memberships' })).toBeInTheDocument()
    unmount()
    wrap({ ...records, capabilities: [] })
    expect(screen.getByRole('heading', { name: /page not found/i })).toBeInTheDocument()
  })
})
