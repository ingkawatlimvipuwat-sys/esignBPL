import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import '../i18n'
import AccountPage from '../pages/AccountPage'
import { SignInRequired, loginHref } from './AuthGate'

const me = { id: 'u', displayName: 'Nok T.', capabilities: [], adminDepartmentIds: [], memberDepartmentIds: [] }
const wrap = (ui: React.ReactNode) => render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>)

describe('sign in and sign out', () => {
  let calls: { url: string; method: string }[]
  beforeEach(() => {
    calls = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      calls.push({ url, method: init?.method ?? 'GET' })
      if (url.endsWith('/antiforgery')) return new Response(JSON.stringify({ token: 't' }), { headers: { 'content-type': 'application/json' } })
      if (url.includes('/dev/users')) return new Response('[]', { headers: { 'content-type': 'application/json' } })
      return new Response(null, { status: 204 })
    }))
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign, pathname: '/documents/42', search: '?tab=activity' })
  })
  afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs() })

  it('builds a login link carrying the current local path', () => {
    expect(loginHref('/documents/42?tab=activity')).toBe('/auth/login?returnUrl=%2Fdocuments%2F42%3Ftab%3Dactivity')
  })

  it('production sign-in link goes to the server login endpoint', () => {
    vi.stubEnv('DEV', false)
    wrap(<SignInRequired />)
    expect(screen.getByRole('link', { name: /sign in|เข้าสู่ระบบ/i })).toHaveAttribute('href', '/auth/login?returnUrl=%2Fdocuments%2F42%3Ftab%3Dactivity')
  })

  it('account page signs out through the API and reloads the app root', async () => {
    wrap(<AccountPage me={me} />)
    await userEvent.click(screen.getByRole('button', { name: /sign out|ออกจากระบบ/i }))
    await waitFor(() => expect(window.location.assign).toHaveBeenCalledWith('/'))
    expect(calls).toContainEqual({ url: '/api/v1/auth/logout', method: 'POST' })
  })
})
