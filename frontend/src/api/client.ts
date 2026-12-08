let xsrf: Promise<string> | null = null

async function fetchXsrf(): Promise<string> {
  const r = await fetch('/api/v1/antiforgery', { credentials: 'same-origin' })
  if (!r.ok) throw new ApiError(r.status, String(r.status), null)
  return ((await r.json()) as { token: string }).token
}

function ensureXsrf(): Promise<string> {
  if (!xsrf) {
    xsrf = fetchXsrf()
    xsrf.catch(() => { xsrf = null })
  }
  return xsrf
}

/** The token is bound to the signed-in identity: call after login or user switch. */
export function clearXsrf() { xsrf = null }

export class ApiError extends Error {
  constructor(public status: number, public type: string, public body: unknown) { super(type) }
  /** Field to error-code map of a 422 validation_error response. */
  get fieldErrors(): Record<string, string[]> {
    return (this.body as { errors?: Record<string, string[]> } | null)?.errors ?? {}
  }
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const method = (init.method ?? 'GET').toUpperCase()
  const unsafe = method !== 'GET' && method !== 'HEAD'

  const send = async () => {
    const headers = new Headers(init.headers)
    if (unsafe) headers.set('X-XSRF-TOKEN', await ensureXsrf())
    if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
    return fetch(`/api/v1${path}`, { ...init, headers, credentials: 'same-origin' })
  }

  let r = await send()
  const read = async (res: Response): Promise<unknown> => {
    const text = await res.text()
    if (!text) return undefined
    if (!res.headers.get('content-type')?.includes('json')) return text
    try { return JSON.parse(text) } catch { return text }
  }
  let body: unknown = r.status === 204 ? undefined : await read(r)
  if (unsafe && r.status === 400 && (body as { type?: string } | undefined)?.type === 'csrf') {
    clearXsrf()   // stale token (e.g. session changed elsewhere): fetch a new one and retry once
    r = await send()
    body = r.status === 204 ? undefined : await read(r)
  }
  if (!r.ok) {
    const type = typeof body === 'object' && body && 'type' in body ? String((body as { type: unknown }).type) : String(r.status)
    throw new ApiError(r.status, type, body)
  }
  return body as T
}

export const newIdempotencyKey = () => crypto.randomUUID()
