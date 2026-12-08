import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { DocumentListItem } from '../api/types'
import MyRequestsPage from './MyRequestsPage'

const item = (id: string, status: 'Draft' | 'Registered'): DocumentListItem => ({
  id, reference: `DOC-2026-00000${id}`, title: `Doc ${id}`, departmentId: 'd', departmentNameEn: 'Finance', departmentNameTh: 'การเงิน',
  typeId: 't', typeNameEn: 'Memo', typeNameTh: 'บันทึก', status, classification: 'GeneralInternal', signatureMethod: 'None', provenance: 'Registered',
  documentDate: null, dueDate: null, createdAt: '2026-11-03T07:32:08Z', ownerId: 'o', ownerDisplayName: 'O', tags: [], excerpt: null,
})
afterEach(() => vi.unstubAllGlobals())

const counts = { notFinished: 1, finished: 30, all: 31 }
function stub() {
  const fetchMock = vi.fn(async (url: string) => {
    const u = new URL(url, 'http://x')
    const status = u.searchParams.get('status')
    const page = Number(u.searchParams.get('page') ?? 1)
    const body = status === 'notFinished' ? { items: [item('1', 'Draft')], total: 1, page: 1, pageSize: 25 }
      : status === 'finished' ? { items: [item(page === 1 ? '2' : '3', 'Registered')], total: 30, page, pageSize: 25 }
      : { items: [item('1', 'Draft')], total: 31, page, pageSize: 25 }
    return new Response(JSON.stringify({ ...body, counts }), { headers: { 'content-type': 'application/json' } })
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

describe('MyRequestsPage', () => {
  it('uses server-side status filter, counts from the API, and keyboard tab navigation', async () => {
    await i18n.changeLanguage('en')
    const fetchMock = stub()
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><MyRequestsPage /></MemoryRouter></QueryClientProvider>)
    expect(await screen.findByRole('link', { name: 'Doc 1' })).toBeInTheDocument()
    expect(fetchMock.mock.calls[0][0]).toContain('status=notFinished')
    expect(screen.getByRole('tab', { name: /Finished/ })).toHaveTextContent('30')
    const user = userEvent.setup()
    screen.getByRole('tab', { name: /Not finished/ }).focus()
    await user.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: /Finished/, selected: true })).toHaveFocus()
    expect(await screen.findByRole('link', { name: 'Doc 2' })).toBeInTheDocument()
    await user.keyboard('{End}')
    expect(screen.getByRole('tab', { name: /^All/, selected: true })).toBeInTheDocument()
  })

  it('pages with Previous and Next', async () => {
    await i18n.changeLanguage('en')
    const fetchMock = stub()
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><MyRequestsPage /></MemoryRouter></QueryClientProvider>)
    await userEvent.click(await screen.findByRole('tab', { name: /^Finished/ }))
    expect(await screen.findByRole('link', { name: 'Doc 2' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByRole('link', { name: 'Doc 3' })).toBeInTheDocument()
    expect(fetchMock.mock.calls.at(-1)![0]).toContain('page=2')
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled()
  })
})
