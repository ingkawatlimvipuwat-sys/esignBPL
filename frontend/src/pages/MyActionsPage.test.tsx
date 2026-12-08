import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '../i18n'
import i18n from '../i18n'
import type { ActionsResponse } from '../api/types'
import MyActionsPage from './MyActionsPage'

function mockActions(body: ActionsResponse) {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } })))
}
function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={qc}><MemoryRouter><MyActionsPage /></MemoryRouter></QueryClientProvider>)
}
afterEach(() => vi.unstubAllGlobals())

const confirm = { kind: 'confirm_registration' as const, documentId: 'd1', reference: 'DOC-2026-000001', title: 'Travel policy', createdAt: '2026-11-03T07:32:08Z', requestId: null, reason: null, requestedByDisplayName: null, targetUserDisplayName: null }
const exclusion = { kind: 'exclusion_request' as const, documentId: 'd2', reference: 'DOC-2026-000002', title: 'Budget memo', createdAt: '2026-11-03T07:32:08Z', requestId: 'r1', reason: 'Conflict of interest', requestedByDisplayName: 'Pim S.', targetUserDisplayName: 'Krit W.' }

describe('MyActionsPage', () => {
  it('renders both item kinds in their tabs, linking to the document', async () => {
    await i18n.changeLanguage('en')
    mockActions({ items: [confirm, exclusion], truncated: false })
    renderPage()
    const link = await screen.findByRole('link', { name: 'Travel policy' })
    expect(link).toHaveAttribute('href', '/documents/d1')
    await userEvent.click(screen.getByRole('tab', { name: /exclusion requests/i }))
    expect(await screen.findByRole('link', { name: 'Budget memo' })).toHaveAttribute('href', '/documents/d2')
    expect(screen.getByText(/Pim S\. asks to exclude Krit W\./)).toBeInTheDocument()
    expect(screen.getByText(/Conflict of interest/)).toBeInTheDocument()
  })

  it('shows an empty state when nothing is waiting', async () => {
    await i18n.changeLanguage('en')
    mockActions({ items: [], truncated: false })
    renderPage()
    expect(await screen.findByText('Nothing is waiting on you')).toBeInTheDocument()
  })

  it('warns when the list is truncated', async () => {
    await i18n.changeLanguage('en')
    mockActions({ items: [confirm], truncated: true })
    renderPage()
    expect(await screen.findByText(/More items exist than are shown/)).toBeInTheDocument()
  })

  it('renders Thai copy', async () => {
    await i18n.changeLanguage('th')
    mockActions({ items: [], truncated: false })
    renderPage()
    expect(await screen.findByText('ไม่มีงานที่รอคุณ')).toBeInTheDocument()
    await i18n.changeLanguage('en')
  })
})
