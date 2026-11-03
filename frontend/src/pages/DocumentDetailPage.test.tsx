import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { DocumentDetail } from '../api/types'
import DocumentDetailPage from './DocumentDetailPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const detail = (over: Partial<DocumentDetail> = {}): DocumentDetail => ({
  id: 'd1', reference: 'DOC-2026-000001', title: 'Travel policy', description: null, departmentId: 'dp', departmentNameEn: 'Finance', departmentNameTh: 'การเงิน',
  typeId: 't', typeNameEn: 'Memo', typeNameTh: 'บันทึก', status: 'Draft', classification: 'DepartmentRestricted', signatureMethod: 'None', provenance: 'Registered',
  documentDate: null, dueDate: null, createdAt: '2026-11-03T07:32:08Z', creatorId: 'c', creatorDisplayName: 'Pim S.', ownerId: 'o', ownerDisplayName: 'Nok T.', tags: [],
  concurrencyToken: 7, permissions: { canManageAccess: true, canAddVersion: true, canConfirm: true, canRequestExclusion: false },
  versions: [{ id: 'v1', number: 1, createdAt: '2026-11-03T07:32:08Z', createdByDisplayName: 'Pim S.', manifestSha256: 'a'.repeat(64),
    files: [{ id: 'f1', originalFilename: 'memo.pdf', sizeBytes: 20480, sha256: 'b'.repeat(64), pageCount: 2, hasExtractableText: true }] }],
  ...over,
})

let doc: () => Response
let confirmBodies: unknown[]
let confirmResponse: () => Response

beforeEach(async () => {
  await i18n.changeLanguage('en')
  confirmBodies = []
  doc = () => json(detail())
  confirmResponse = () => json({ id: 'd1', status: 'Registered', concurrencyToken: 8 })
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    if (u.pathname.endsWith('/antiforgery')) return json({ token: 'x' })
    if (u.pathname.endsWith('/confirm')) { confirmBodies.push(JSON.parse(init!.body as string)); return confirmResponse() }
    if (u.pathname.endsWith('/activity')) return json([{ occurredAt: '2026-11-03T07:32:08Z', actorDisplayName: 'Pim S.', eventType: 'document.registered', summary: {} }])
    if (u.pathname.endsWith('/access')) return json({ policy: [], grants: [], exclusions: [], exclusionCount: 0, canManage: true })
    if (u.pathname.endsWith('/exclusion-requests')) return json([])
    if (u.pathname.endsWith('/access/effective')) return json({ count: 0, truncated: false, people: [] })
    if (u.pathname.endsWith('/documents/d1')) return doc()
    return json({ type: 'not_found' }, 404)
  }))
})
afterEach(() => vi.unstubAllGlobals())

function mount(path = '/documents/d1') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes><Route path="/documents/:id" element={<DocumentDetailPage />} /><Route path="*" element={<p>unknown route</p>} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>)
}

describe('DocumentDetailPage', () => {
  it('renders the header, the four tabs and the inline preview with a download fallback', async () => {
    mount()
    expect(await screen.findByRole('heading', { name: 'Travel policy' })).toBeInTheDocument()
    expect(screen.getAllByRole('tab').map((t) => t.textContent?.replace(/\d+$/, ''))).toEqual(['Details', 'Activity', 'Versions', 'Access'])
    expect(screen.getByText(/never grant access/i)).toBeInTheDocument()
    expect(screen.getAllByText(/label only/i).length).toBeGreaterThan(0)
    expect(document.querySelector('object')?.getAttribute('data')).toBe('/api/v1/documents/d1/files/f1?disposition=inline')
    const user = userEvent.setup()
    await user.click(screen.getByRole('tab', { name: /activity/i }))
    expect(await screen.findByText('Registered as draft')).toBeInTheDocument()
    await user.click(screen.getByRole('tab', { name: /versions/i }))
    expect(screen.getByText('memo.pdf')).toBeInTheDocument()
  })

  it('shows the same not-found page when the API answers 404', async () => {
    doc = () => json({ type: 'not_found' }, 404)
    mount()
    expect(await screen.findByRole('heading', { name: /page not found/i })).toBeInTheDocument()
  })

  it('confirms with the expected version and shows the concurrency message on 409', async () => {
    confirmResponse = () => json({ type: 'concurrency', title: 'changed' }, 409)
    mount()
    const user = userEvent.setup()
    await user.selectOptions(await screen.findByLabelText('Classification'), 'Confidential')
    await user.click(screen.getByRole('button', { name: /confirm and register/i }))
    expect(await screen.findByText(/changed by someone else/i)).toBeInTheDocument()
    expect(confirmBodies[0]).toEqual({ classification: 'Confidential', expectedVersion: 7 })
  })
})
