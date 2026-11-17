import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { DocumentDetail, RouteView } from '../api/types'

// pdf.js needs a real browser; the viewer itself is covered by the Playwright test.
vi.mock('../components/PdfPages', () => ({
  PdfPages: ({ overlay }: { overlay?: (n: number) => unknown }) => <div data-testid="pdf">{overlay?.(1) as never}</div>,
}))
import { RoutePanel } from './RoutePanel'
import SignPage from './SignPage'
import MyActionsPage from './MyActionsPage'

beforeAll(async () => { await i18n.changeLanguage('en') })
afterEach(() => { vi.unstubAllGlobals(); sessionStorage.clear() })

const doc = (over: Partial<DocumentDetail> = {}): DocumentDetail => ({
  id: 'd1', reference: 'DOC-2026-000009', title: 'Budget memo', description: null, departmentId: 'f', departmentNameEn: 'Finance', departmentNameTh: 'การเงิน',
  typeId: 't', typeNameEn: 'Internal memo', typeNameTh: 'บันทึก', status: 'InProgress', classification: 'Confidential', signatureMethod: 'Electronic', provenance: 'Registered',
  documentDate: '2026-11-01', dueDate: null, createdAt: '2026-11-03T07:00:00Z', creatorId: 'c', creatorDisplayName: 'Pim S.', ownerId: 'c', ownerDisplayName: 'Pim S.', tags: [],
  concurrencyToken: 5, permissions: { canManageAccess: false, canAddVersion: false, canConfirm: false, canRequestExclusion: false }, typeElectronicSigningEligible: true,
  verificationState: 'None', currentCustodian: null, currentPaperLocation: null,
  versions: [{ id: 'v1', number: 1, createdAt: '2026-11-03T07:00:00Z', createdByDisplayName: 'Pim S.', manifestSha256: 'a'.repeat(64),
    files: [{ id: 'f1', originalFilename: 'memo.pdf', sizeBytes: 1000, sha256: 'b'.repeat(64), pageCount: 2, hasExtractableText: true, role: 'BasePdf' }] }],
  ...over,
})
const none = { canEdit: false, canSuggest: false, canRelease: false, canFinalise: false, canReturn: false, canResume: false, canStartNewRevision: false }
const field = { page: 1, x: 0.5, y: 0.8, w: 0.3, h: 0.07, confirmed: true }
const person = (id: string, name: string, state: 'signed' | 'to_sign' | 'waiting') => ({
  id: `a-${id}`, userId: id, displayName: name, required: true, status: state === 'signed' ? 'Signed' as const : 'Assigned' as const, state, field,
  signedAt: state === 'signed' ? '2026-11-04T02:00:00Z' : null, changeReason: null, handedOverFromDisplayName: null, replacedByDisplayName: null,
})
const route = (over: Partial<RouteView> = {}, revision: Partial<NonNullable<RouteView['current']>> = {}): RouteView => ({
  status: 'InProgress', signatureMethod: 'Electronic', history: [], myAssignment: null, permissions: none,
  current: { id: 'r1', number: 1, versionId: 'v1', versionNumber: 1, manifestSha256: 'a'.repeat(64), basePdfFileId: 'f1', basePdfSha256: 'b'.repeat(64), pageCount: 2, mode: 'Ordered',
    isFinal: true, open: true, closedAt: null, closedReason: null, concurrencyToken: 9, allCurrentSigned: false,
    stages: [{ id: 's1', order: 1, name: null, released: true, releasedAt: '2026-11-04T01:00:00Z', assignments: [person('u1', 'Krit W.', 'to_sign')] },
             { id: 's2', order: 2, name: null, released: false, releasedAt: null, assignments: [person('u2', 'Wipa K. (VP)', 'waiting')] }], ...revision },
  ...over,
})

type Handler = (url: string, init?: RequestInit) => Response | Promise<Response> | undefined
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
/** Routes fetch by URL; `extra` answers first, then the usual reads. Returns the list of calls. */
function mockApi(d: DocumentDetail, r: RouteView, extra: Handler = () => undefined) {
  const calls: { url: string; init?: RequestInit }[] = []
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    calls.push({ url, init })
    const special = await extra(url, init)
    if (special) return special
    if (url.endsWith('/antiforgery')) return json({ token: 'x' })
    if (url.endsWith('/route')) return json(r)
    if (url.endsWith('/me/signature')) return json({ hasSignature: false, strokes: null, createdAt: null })
    if (url.endsWith('/signing/intent')) return json({ en: 'I intend to sign this document.', th: 'ข้าพเจ้ามีเจตนาลงนามในเอกสารนี้' })
    if (url.endsWith('/documents/d1')) return json(d)
    return json({}, 404)
  }))
  return calls
}
function show(ui: React.ReactNode, path = '/documents/d1/sign') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}><Routes>
    <Route path="/documents/:id/sign" element={ui} /><Route path="/documents/:id" element={<p>document page</p>} /><Route path="/" element={ui} />
  </Routes></MemoryRouter></QueryClientProvider>)
}

describe('RoutePanel', () => {
  it('gives a signer whose stage is open one clear next step', async () => {
    mockApi(doc(), route({ myAssignment: { id: 'a-u1', canSign: true, signBlockedReason: null, canHandOver: true, canReject: true, canReturn: true } }))
    show(<RoutePanel d={doc()} />)
    expect(await screen.findByRole('link', { name: 'Read and sign' })).toHaveAttribute('href', '/documents/d1/sign')
    expect(screen.getByText('Waiting for: Krit W.')).toBeInTheDocument()
    expect(screen.getByText(/not yet their turn/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Replace' })).not.toBeInTheDocument()          // no admin controls for a signer
    await userEvent.click(screen.getByText('Other options'))
    for (const name of ['Return for correction', 'Hand over to someone else', 'Reject']) expect(screen.getByRole('button', { name })).toBeInTheDocument()
  })

  it('tells a signer it is not yet their turn and offers no way to sign', async () => {
    mockApi(doc(), route({ myAssignment: { id: 'a-u2', canSign: false, signBlockedReason: 'not_released', canHandOver: true, canReject: true, canReturn: true } }))
    show(<RoutePanel d={doc()} />)
    expect(await screen.findByText('Assigned to you — not yet your turn.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Read and sign' })).not.toBeInTheDocument()
  })

  it('says "route not final" when everyone signed, and lets the admin mark it final', async () => {
    const r = route({ permissions: { ...none, canEdit: true, canFinalise: true } }, { isFinal: false, allCurrentSigned: true,
      stages: [{ id: 's1', order: 1, name: null, released: true, releasedAt: null, assignments: [person('u1', 'Krit W.', 'signed')] }] })
    const calls = mockApi(doc(), r, (url) => (url.endsWith('/route/finalise') ? json(r) : undefined))
    show(<RoutePanel d={doc()} />)
    expect(await screen.findByText(/All current signatures collected; route not final\./)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Mark as final' }))
    await waitFor(() => expect(calls.some((c) => c.url.endsWith('/route/finalise'))).toBe(true))
    expect(JSON.parse(String(calls.find((c) => c.url.endsWith('/route/finalise'))!.init!.body))).toEqual({ isFinal: true, expectedVersion: 9 })
  })

  it('shows a missing signature spot to the admin as the next step', async () => {
    const r = route({ permissions: { ...none, canEdit: true } })
    r.current!.stages[1].assignments[0].field = null
    mockApi(doc(), r)
    show(<RoutePanel d={doc()} />)
    const row = (await screen.findByText('Wipa K. (VP)')).closest('li')!
    expect(within(row).getByRole('button', { name: 'Place signature' })).toBeInTheDocument()
    expect(within(row).getByText(/no spot yet/)).toBeInTheDocument()
  })

  it('completed: offers the signed PDF and says what the record means', async () => {
    const d = doc({ status: 'Completed' })
    d.versions[0].files.push({ id: 'f9', originalFilename: 'x-signed.pdf', sizeBytes: 2000, sha256: 'c'.repeat(64), pageCount: 3, hasExtractableText: true, role: 'FinalPdf' })
    const closed = { ...route().current!, open: false, closedAt: '2026-11-05T03:00:00Z', closedReason: 'completed' }
    mockApi(d, route({ status: 'Completed', current: null, history: [closed] }))
    show(<RoutePanel d={d} />)
    expect(await screen.findByRole('link', { name: 'Download signed PDF' })).toHaveAttribute('href', '/api/v1/documents/d1/files/f9?disposition=attachment')
    expect(screen.getByText(/It does not prove handwriting/)).toBeInTheDocument()
  })
})

describe('SignPage', () => {
  const mine = { id: 'a-u1', canSign: true, signBlockedReason: null, canHandOver: true, canReject: true, canReturn: true }
  function draw() {
    const pad = screen.getByRole('img', { name: /Signature pad/ })
    pad.getBoundingClientRect = () => ({ left: 0, top: 0, width: 300, height: 100, right: 300, bottom: 100, x: 0, y: 0, toJSON: () => ({}) })
    fireEvent.pointerDown(pad, { pointerId: 1, clientX: 30, clientY: 50 })
    for (let i = 1; i <= 12; i++) fireEvent.pointerMove(pad, { pointerId: 1, clientX: 30 + 18 * i, clientY: 50 + (i % 2 ? 20 : -20) })
    fireEvent.pointerUp(pad, { pointerId: 1 })
  }
  async function toConfirm() {
    expect(await screen.findByText('Your signature', { selector: '.spot span' })).toBeInTheDocument()   // own spot marked on the page
    await userEvent.click(screen.getByRole('button', { name: 'Sign' }))
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled()                                 // empty pad
    draw()
    await userEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(screen.getByRole('heading', { name: 'Check before you sign' })).toBeInTheDocument()
  }

  it('signs only after intent is ticked, sends what was shown, and says Signed only on the server answer', async () => {
    const calls = mockApi(doc(), route({ myAssignment: mine }), (url, init) =>
      url.endsWith('/signatures') && init?.method === 'POST' ? json({ evidenceId: 'e1', signedAt: '2026-11-04T03:00:00Z', evidenceSha256: 'd'.repeat(64), status: 'InProgress', replayed: false }, 201) : undefined)
    show(<SignPage />)
    await toConfirm()
    expect(screen.getByText(/Budget memo/, { selector: 'dd' })).toBeInTheDocument()
    expect(screen.getByText('Stage 1', { selector: 'dd' })).toBeInTheDocument()
    const sign = screen.getByRole('button', { name: 'Sign' })
    expect(sign).toBeDisabled()
    expect(screen.queryByRole('heading', { name: 'Signed' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByLabelText('I intend to sign this document.'))
    await userEvent.click(sign)
    expect(await screen.findByRole('heading', { name: 'Signed' })).toBeInTheDocument()
    const sent = calls.find((c) => c.url.endsWith('/signatures') && c.init?.method === 'POST')!
    const body = JSON.parse(String(sent.init!.body))
    expect(body).toMatchObject({ assignmentId: 'a-u1', versionId: 'v1', revisionId: 'r1', manifestSha256: 'a'.repeat(64), useStored: false, intentConfirmed: true, intentLanguage: 'en' })
    expect(body.strokes.strokes[0].length).toBeGreaterThan(8)
    expect(new Headers(sent.init!.headers).get('Idempotency-Key')).toBeTruthy()
  })

  it('a lost connection says "not confirmed" and the retry repeats the same key', async () => {
    let attempts = 0
    const calls = mockApi(doc(), route({ myAssignment: mine }), (url, init) => {
      if (!url.endsWith('/signatures') || init?.method !== 'POST') return undefined
      if (attempts++ === 0) throw new TypeError('Failed to fetch')
      return json({ evidenceId: 'e1', signedAt: '2026-11-04T03:00:00Z', evidenceSha256: 'd'.repeat(64), status: 'Finalising', replayed: true })
    })
    show(<SignPage />)
    await toConfirm()
    await userEvent.click(screen.getByLabelText('I intend to sign this document.'))
    await userEvent.click(screen.getByRole('button', { name: 'Sign' }))
    expect(await screen.findByText(/the signature is not confirmed/)).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Signed' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByRole('heading', { name: 'Signed' })).toBeInTheDocument()
    expect(screen.getByText('Everyone has signed. The final PDF is being made.')).toBeInTheDocument()
    const keys = calls.filter((c) => c.url.endsWith('/signatures') && c.init?.method === 'POST').map((c) => new Headers(c.init!.headers).get('Idempotency-Key'))
    expect(keys).toHaveLength(2); expect(keys[0]).toBe(keys[1])
  })

  it('a changed document signs nothing and offers the current version', async () => {
    mockApi(doc(), route({ myAssignment: mine }), (url, init) =>
      url.endsWith('/signatures') && init?.method === 'POST' ? json({ type: 'stale_version', title: 'changed' }, 409) : undefined)
    show(<SignPage />)
    await toConfirm()
    await userEvent.click(screen.getByLabelText('I intend to sign this document.'))
    await userEvent.click(screen.getByRole('button', { name: 'Sign' }))
    expect(await screen.findByText(/The document changed after you opened it\. Nothing was signed\./)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Open the current version' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Sign' })).toBeDisabled()
  })

  it('asks for identity confirmation when the server requires it', async () => {
    mockApi(doc(), route({ myAssignment: mine }), (url, init) =>
      url.endsWith('/signatures') && init?.method === 'POST' ? json({ type: 'reauthentication_required' }, 401) : undefined)
    show(<SignPage />)
    await toConfirm()
    await userEvent.click(screen.getByLabelText('I intend to sign this document.'))
    await userEvent.click(screen.getByRole('button', { name: 'Sign' }))
    expect(await screen.findByText("Confirm it's you, then press Sign again.")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Confirm it's you" })).toBeInTheDocument()
  })

  it('offers no signing when it is not the person\'s turn', async () => {
    mockApi(doc(), route({ myAssignment: { ...mine, canSign: false, signBlockedReason: 'not_released' } }))
    show(<SignPage />)
    expect(await screen.findByText('Assigned to you — not yet your turn.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Sign' })).not.toBeInTheDocument()
  })
})

describe('MyActionsPage (signing)', () => {
  it('lists what to sign first, and what is coming without a sign button', async () => {
    const item = (kind: 'to_sign' | 'assigned_not_released', id: string, title: string) =>
      ({ kind, documentId: id, reference: 'DOC-1', title, createdAt: '2026-11-03T07:32:08Z', requestId: null, reason: null, requestedByDisplayName: null, targetUserDisplayName: null })
    vi.stubGlobal('fetch', vi.fn(async () => json({ items: [item('assigned_not_released', 'd2', 'Later memo'), item('to_sign', 'd1', 'Sign me')], truncated: false })))
    show(<MyActionsPage />, '/')
    expect(await screen.findByRole('tab', { name: /To sign/, selected: true })).toBeInTheDocument()
    const rows = screen.getAllByRole('listitem')
    expect(rows[0]).toHaveTextContent('Sign me')
    expect(within(rows[0]).getByRole('link', { name: 'Read and sign' })).toHaveAttribute('href', '/documents/d1/sign')
    expect(rows[1]).toHaveTextContent('not yet your turn')
    expect(within(rows[1]).queryByRole('link', { name: 'Read and sign' })).not.toBeInTheDocument()
  })
})
