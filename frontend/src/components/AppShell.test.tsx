import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render as rtlRender, screen } from '@testing-library/react'
import type { ReactElement } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import '../i18n'
import { AppShell } from './AppShell'

const render = (ui: ReactElement) => rtlRender(<QueryClientProvider client={new QueryClient()}>{ui}</QueryClientProvider>)
const base = { id: 'u', displayName: 'Nok T.', adminDepartmentIds: [], memberDepartmentIds: [] }

beforeEach(() => { vi.stubGlobal('fetch', vi.fn(async () => new Response('[]', { headers: { 'content-type': 'application/json' } }))) })
afterEach(() => vi.unstubAllGlobals())

describe('AppShell navigation', () => {
  it('hides admin settings without an admin capability', () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: [] }}><div /></AppShell></MemoryRouter>)
    expect(screen.queryByRole('link', { name: /admin settings|ตั้งค่าผู้ดูแล/i })).toBeNull()
  })
  it('shows admin settings for records administrators', () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: ['RecordsAdministration'] }}><div /></AppShell></MemoryRouter>)
    expect(screen.getAllByRole('link', { name: /admin settings|ตั้งค่าผู้ดูแล/i }).length).toBeGreaterThan(0)
  })
  it('shows admin settings for department administrators', () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: [], adminDepartmentIds: ['d'] }}><div /></AppShell></MemoryRouter>)
    expect(screen.getAllByRole('link', { name: /admin settings|ตั้งค่าผู้ดูแล/i }).length).toBeGreaterThan(0)
  })
  it('marks the current destination with aria-current', () => {
    render(<MemoryRouter initialEntries={['/requests']}><AppShell me={{ ...base, capabilities: [] }}><div /></AppShell></MemoryRouter>)
    const current = screen.getAllByRole('link').filter((l) => l.getAttribute('aria-current') === 'page')
    expect(current.length).toBeGreaterThan(0)
    expect(current.every((l) => l.getAttribute('href') === '/requests')).toBe(true)
  })
  it('labels the development user switcher as development only', async () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: [] }}><div /></AppShell></MemoryRouter>)
    expect(await screen.findByText(/development only|สำหรับการพัฒนาเท่านั้น/i)).toBeInTheDocument()
  })
})
