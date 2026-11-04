import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { AccessView } from '../api/types'
import { AccessPanel, AccessPanelView } from './AccessPanel'

const view = {
  policy: [{ kind: 'md', label: 'MD', count: 1 }, { kind: 'vp', label: 'All VPs', count: 6 }],
  grants: [], exclusions: [{ id: 'e1', principalKind: 'User' as const, principalId: 'u', displayName: 'Kanya R.', reason: 'conflict of interest', createdBy: 'Nok T.', createdAt: '2026-11-02T09:20:03Z' }],
  canManage: false,
}

describe('AccessPanelView', () => {
  it('shows exclusions with reason and hides manage controls when not permitted', () => {
    render(<AccessPanelView view={view} />)
    expect(screen.getByText(/Kanya R\./)).toBeInTheDocument()
    expect(screen.getByText(/conflict of interest/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /remove|ลบ/i })).toBeNull()
    expect(screen.getByText(/always|เสมอ/i)).toBeInTheDocument()
  })
})

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const managerView: AccessView = {
  policy: [{ kind: 'md', label: 'Managing Director', count: 1 }, { kind: 'creator', label: 'Creator', count: 1 }],
  grants: [], exclusionCount: 0, canManage: true,
  exclusions: [],
}
let posted: unknown[]
let nonManagerExcluded = 0

function mount(permissions = { canManageAccess: true, canAddVersion: false, canConfirm: false, canRequestExclusion: false }) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={qc}><AccessPanel documentId="d1" permissions={permissions} /></QueryClientProvider>)
}

beforeEach(async () => {
  await i18n.changeLanguage('en')
  posted = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    if (u.pathname.endsWith('/antiforgery')) return json({ token: 'x' })
    if (u.pathname.endsWith('/principals')) return json([{ id: 'p1', kind: 'User', displayName: 'Kanya R.', key: null }])
    if (u.pathname.endsWith('/access/effective')) return json({ count: 2, truncated: false, people: [{ userId: 'a', displayName: 'Arun S.', via: 'vp' }, { userId: 'b', displayName: 'Mai P.', via: 'department_admin' }] })
    if (u.pathname.endsWith('/access') && init?.method === 'POST') {
      posted.push(JSON.parse(init.body as string))
      return json({ type: 'md_cannot_be_excluded', title: 'x' }, 409)
    }
    if (u.pathname.endsWith('/access')) return json(permissionsNonManager ? { ...managerView, canManage: false, exclusionCount: nonManagerExcluded, exclusions: nonManagerExcluded ? [{ id: 'x1', principalKind: 'User', principalId: 'u9', displayName: 'Kanya R. (VP)', reason: 'Synthetic reason', createdBy: 'u1', createdByDisplayName: 'Nok T.', createdAt: '2026-11-02T09:20:03Z' }] : [] } : managerView)
    if (u.pathname.endsWith('/exclusion-requests')) return json([])
    return json({})
  }))
})
let permissionsNonManager = false
afterEach(() => { vi.unstubAllGlobals(); permissionsNonManager = false })

describe('AccessPanel (manager)', () => {
  it('requires a reason for an exclusion and shows the server conflict', async () => {
    mount()
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText(/person, role or group/i), 'Kan')
    await user.click(await screen.findByRole('button', { name: /Kanya R\./ }, { timeout: 2000 }))
    await user.click(screen.getByRole('radio', { name: /exclude/i }))
    await user.click(screen.getByRole('button', { name: /^exclude$/i }))
    expect(await screen.findByText('Enter a reason.')).toBeInTheDocument()
    expect(posted).toHaveLength(0)
    await user.type(screen.getByLabelText(/reason \(required\)/i), 'conflict')
    await user.click(screen.getByRole('button', { name: /^exclude$/i }))
    expect(await screen.findByText('The Managing Director cannot be excluded.')).toBeInTheDocument()
    expect(posted[0]).toMatchObject({ principalKind: 'User', principalId: 'p1', effect: 'Exclude', reason: 'conflict' })
  })

  it('opens the effective viewers dialog and closes it with Escape', async () => {
    mount()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: /preview effective viewers/i }))
    const dialog = await screen.findByRole('dialog', { name: /effective viewers/i })
    expect(await within(dialog).findByText('Arun S.')).toBeInTheDocument()
    await user.keyboard('{Escape}')
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
  })

  it('shows the exclusion list to a non-manager without remove controls', async () => {
    permissionsNonManager = true; nonManagerExcluded = 1
    mount({ canManageAccess: false, canAddVersion: false, canConfirm: false, canRequestExclusion: false })
    expect(await screen.findByText(/Kanya R\./)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /remove/i })).toBeNull()
    expect(screen.queryByRole('button', { name: /preview effective/i })).toBeNull()
  })
})
