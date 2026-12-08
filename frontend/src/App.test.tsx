import { render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from './i18n'
import App from './App'

const res = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })

afterEach(() => { vi.unstubAllGlobals(); window.history.pushState({}, '', '/') })

describe('App auth states', () => {
  it('shows a sign-in screen on 401 (with the dev switcher in development)', async () => {
    await i18n.changeLanguage('en')
    vi.stubGlobal('fetch', vi.fn(async (url: string) => (url.includes('/dev/users') ? res(200, []) : res(401))))
    render(<App />)
    expect(await screen.findByRole('heading', { name: 'Sign in required' })).toBeInTheDocument()
    expect(await screen.findByText(/development only/i)).toBeInTheDocument()
  })
  it('shows an inactive-account screen on 403 account_inactive', async () => {
    await i18n.changeLanguage('th')
    vi.stubGlobal('fetch', vi.fn(async () => res(403, { type: 'account_inactive', status: 403 })))
    render(<App />)
    expect(await screen.findByRole('heading', { name: 'บัญชีของคุณไม่ได้เปิดใช้งาน' })).toBeInTheDocument()
    await i18n.changeLanguage('en')
  })
})
