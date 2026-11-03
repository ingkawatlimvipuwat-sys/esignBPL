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

describe('MyRequestsPage', () => {
  it('filters by status tabs with counts and supports arrow keys', async () => {
    await i18n.changeLanguage('en')
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ items: [item('1', 'Draft'), item('2', 'Registered'), item('3', 'Registered')], total: 3, page: 1, pageSize: 100 }), { headers: { 'content-type': 'application/json' } })))
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><MyRequestsPage /></MemoryRouter></QueryClientProvider>)
    expect(await screen.findByRole('link', { name: 'Doc 1' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Doc 2' })).toBeNull()
    const user = userEvent.setup()
    screen.getByRole('tab', { name: /Not finished/ }).focus()
    await user.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: /Finished/, selected: true })).toHaveFocus()
    expect(screen.getByRole('link', { name: 'Doc 2' })).toBeInTheDocument()
    await user.keyboard('{End}')
    expect(screen.getByRole('tab', { name: /^All/, selected: true })).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: /Doc \d/ })).toHaveLength(3)
  })
})
