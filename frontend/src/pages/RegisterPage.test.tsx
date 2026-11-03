import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { DocumentListItem } from '../api/types'
import RegisterPage from './RegisterPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const item = (over: Partial<DocumentListItem> = {}): DocumentListItem => ({
  id: 'a', reference: 'DOC-2026-000001', title: 'Travel policy', departmentId: 'd1', departmentNameEn: 'Finance', departmentNameTh: 'การเงิน',
  typeId: 't1', typeNameEn: 'Memo', typeNameTh: 'บันทึก', status: 'Registered', classification: 'GeneralInternal', signatureMethod: 'None', provenance: 'Registered',
  documentDate: '2026-11-01', dueDate: null, createdAt: '2026-11-03T07:32:08Z', ownerId: 'o', ownerDisplayName: 'O', tags: [], excerpt: null, ...over,
})

let calls: string[]
let savedViews: { id: string; name: string; query: Record<string, unknown> }[]
let posted: unknown[]
let docs: (url: URL) => unknown

beforeEach(async () => {
  await i18n.changeLanguage('en')
  calls = []; posted = []; savedViews = []
  docs = () => ({ items: [item()], total: 1, page: 1, pageSize: 25 })
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    if (u.pathname.endsWith('/antiforgery')) return json({ token: 'x' })
    if (u.pathname.endsWith('/saved-views')) {
      if (init?.method === 'POST') {
        const b = JSON.parse(init.body as string); posted.push(b)
        const v = { id: 'v' + savedViews.length, ...b }; savedViews.push(v); return json(v, 201)
      }
      return json(savedViews)
    }
    if (u.pathname.includes('/saved-views/') && init?.method === 'DELETE') { savedViews = []; return new Response(null, { status: 204 }) }
    if (u.pathname.endsWith('/departments')) return json([{ id: 'd1', code: 'FIN', nameEn: 'Finance', nameTh: 'การเงิน', isActive: true }])
    if (u.pathname.endsWith('/document-types')) return json([{ id: 't1', key: 'memo', nameEn: 'Memo', nameTh: 'บันทึก', isActive: true }])
    if (u.pathname.endsWith('/documents')) { calls.push(u.search); return json(docs(u)) }
    return json({})
  }))
})
afterEach(() => vi.unstubAllGlobals())

const renderPage = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter><RegisterPage /></MemoryRouter></QueryClientProvider>)

describe('RegisterPage', () => {
  it('lists documents with count footer, Unknown date in italics and imported label', async () => {
    docs = () => ({ items: [item(), item({ id: 'b', title: 'Old lease', documentDate: null, provenance: 'Imported' })], total: 30, page: 1, pageSize: 25 })
    renderPage()
    expect(await screen.findByRole('link', { name: 'Old lease' })).toHaveAttribute('href', '/documents/b')
    expect(screen.getByText('Unknown').tagName).toBe('EM')
    expect(within(screen.getByRole('table')).getByText('Imported')).toBeInTheDocument()
    expect(screen.getByText('Showing 1–2 of 30 documents you can access')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled()
  })

  it('debounces search by 300 ms and calls the API with q', async () => {
    renderPage()
    await screen.findByRole('link', { name: 'Travel policy' })
    const before = calls.length
    const user = userEvent.setup()
    await user.type(screen.getByRole('searchbox'), 'travel')
    expect(calls.length).toBe(before)   // nothing sent while typing
    await waitFor(() => expect(calls.at(-1)).toContain('q=travel'), { timeout: 2000 })
    expect(calls.filter((c) => c.includes('q='))).toHaveLength(1)
  })

  it('sends filters as API query parameters', async () => {
    renderPage()
    await screen.findByRole('link', { name: 'Travel policy' })
    const user = userEvent.setup()
    await waitFor(() => expect(within(screen.getByLabelText('Department')).getByRole('option', { name: 'Finance' })).toBeInTheDocument())
    await user.selectOptions(screen.getByLabelText('Department'), 'd1')
    await user.selectOptions(screen.getByLabelText('Status'), 'Draft')
    await user.selectOptions(screen.getByLabelText('Origin'), 'Imported')
    await waitFor(() => {
      const last = new URLSearchParams(calls.at(-1))
      expect(last.get('departmentId')).toBe('d1'); expect(last.get('status')).toBe('Draft'); expect(last.get('provenance')).toBe('Imported')
    })
  })

  it('highlights matches with <mark> and never injects HTML from the excerpt', async () => {
    const evil = 'before <img src=x onerror="window.__pwned=1"> travel after'
    docs = () => ({ items: [item({ excerpt: evil })], total: 1, page: 1, pageSize: 25 })
    const { container } = renderPage()
    const user = userEvent.setup()
    await screen.findByRole('link', { name: 'Travel policy' })
    await user.type(screen.getByRole('searchbox'), 'travel')
    await waitFor(() => expect(container.querySelector('mark')).not.toBeNull(), { timeout: 2000 })
    expect(container.querySelector('mark')!.textContent).toBe('travel')
    expect(container.querySelector('img')).toBeNull()
    expect(container.querySelector('.excerpt')!.textContent).toBe(evil)
    expect((window as unknown as { __pwned?: number }).__pwned).toBeUndefined()
  })

  it('creates and deletes saved views using the filter object as the query', async () => {
    renderPage()
    const user = userEvent.setup()
    await screen.findByRole('link', { name: 'Travel policy' })
    await waitFor(() => expect(within(screen.getByLabelText('Status')).getByRole('option', { name: 'Draft' })).toBeInTheDocument())
    await user.selectOptions(screen.getByLabelText('Status'), 'Draft')
    await user.click(screen.getByRole('button', { name: 'Save current view' }))
    await user.type(screen.getByLabelText('View name'), 'My drafts')
    await user.click(screen.getByRole('button', { name: 'Save view' }))
    expect(await screen.findByRole('button', { name: 'My drafts' })).toBeInTheDocument()
    expect(posted).toEqual([{ name: 'My drafts', query: { status: 'Draft' } }])
    await user.click(screen.getByRole('button', { name: 'Delete saved view My drafts' }))
    expect(savedViews).toHaveLength(1)   // not deleted until confirmed
    await user.click(screen.getByRole('button', { name: 'Delete' }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'My drafts' })).toBeNull())
  })

  it('shows an empty state', async () => {
    docs = () => ({ items: [], total: 0, page: 1, pageSize: 25 })
    renderPage()
    expect(await screen.findByText('No documents found')).toBeInTheDocument()
  })

  it('sorts by clicking column headers and exposes aria-sort', async () => {
    renderPage()
    await screen.findByRole('table')
    expect(screen.getByRole('columnheader', { name: /Document date/ })).toHaveAttribute('aria-sort', 'descending')
    expect(new URLSearchParams(calls.at(-1)).get('sort')).toBe('documentDate_desc')
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Sort by Reference' }))
    await waitFor(() => expect(new URLSearchParams(calls.at(-1)).get('sort')).toBe('reference_asc'))
    expect(screen.getByRole('columnheader', { name: /Reference/ })).toHaveAttribute('aria-sort', 'ascending')
    await user.click(screen.getByRole('button', { name: 'Sort by Document date' }))
    await waitFor(() => expect(new URLSearchParams(calls.at(-1)).get('sort')).toBe('documentDate_desc'))
  })

  it('collapses filters behind a toggle on phones', async () => {
    vi.stubGlobal('matchMedia', (q: string) => ({ matches: false, media: q, addEventListener() {}, removeEventListener() {} }))
    renderPage()
    await screen.findByRole('link', { name: 'Travel policy' })
    const toggle = screen.getByRole('button', { name: 'Filters · 0' })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    expect(screen.getByLabelText('Department')).not.toBeVisible()
    await userEvent.click(toggle)
    expect(screen.getByLabelText('Department')).toBeVisible()
  })
})
