import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, api, clearXsrf } from './client'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/problem+json' } })

let fetchMock: ReturnType<typeof vi.fn>
beforeEach(() => {
  clearXsrf()
  fetchMock = vi.fn(async (url: string) => (url === '/api/v1/antiforgery' ? json({ token: 'tok-1' }) : json({ ok: true })))
  vi.stubGlobal('fetch', fetchMock)
})
afterEach(() => vi.unstubAllGlobals())

const headerOf = (call: unknown[]) => new Headers((call[1] as RequestInit).headers)

describe('api client', () => {
  it('does not fetch or send an XSRF token on GET', async () => {
    await api('/me')
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(headerOf(fetchMock.mock.calls[0]).get('X-XSRF-TOKEN')).toBeNull()
  })

  it('adds the XSRF token header on POST and reuses it', async () => {
    await api('/documents/1/confirm', { method: 'POST', body: '{}' })
    await api('/documents/1/confirm', { method: 'POST', body: '{}' })
    const posts = fetchMock.mock.calls.filter((c) => c[0] === '/api/v1/documents/1/confirm')
    expect(posts).toHaveLength(2)
    expect(headerOf(posts[0]).get('X-XSRF-TOKEN')).toBe('tok-1')
    expect(headerOf(posts[0]).get('Content-Type')).toBe('application/json')
    expect(fetchMock.mock.calls.filter((c) => c[0] === '/api/v1/antiforgery')).toHaveLength(1)
  })

  it('fetches a fresh token after clearXsrf', async () => {
    await api('/x', { method: 'POST' })
    clearXsrf()
    await api('/x', { method: 'POST' })
    expect(fetchMock.mock.calls.filter((c) => c[0] === '/api/v1/antiforgery')).toHaveLength(2)
  })

  it('maps ProblemDetails to ApiError.type and exposes field errors', async () => {
    fetchMock.mockImplementation(async (url: string) => url === '/api/v1/antiforgery'
      ? json({ token: 't' })
      : json({ type: 'validation_error', title: 'x', status: 422, errors: { title: ['required'] } }, 422))
    const err = (await api('/documents', { method: 'POST', body: '{}' }).catch((e: unknown) => e)) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.status).toBe(422)
    expect(err.type).toBe('validation_error')
    expect(err.fieldErrors).toEqual({ title: ['required'] })
  })

  it('maps 404 not_found', async () => {
    fetchMock.mockImplementation(async () => json({ type: 'not_found', status: 404 }, 404))
    await expect(api('/documents/x')).rejects.toMatchObject({ status: 404, type: 'not_found' })
  })

  it('returns undefined for 204', async () => {
    fetchMock.mockImplementation(async (url: string) => (url === '/api/v1/antiforgery' ? json({ token: 't' }) : new Response(null, { status: 204 })))
    await expect(api('/x', { method: 'DELETE' })).resolves.toBeUndefined()
  })
})
