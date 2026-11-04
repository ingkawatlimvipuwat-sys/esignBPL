import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import type { DocumentDetail, PhysicalView } from '../api/types'
import CoverSheetPage from './CoverSheetPage'
import DocumentDetailPage from './DocumentDetailPage'
import MyActionsPage from './MyActionsPage'
import ReferencePage from './ReferencePage'
import VerifyScanPage from './VerifyScanPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const detail = (over: Partial<DocumentDetail> = {}): DocumentDetail => ({
  id: 'd1', reference: 'DOC-2026-000042', title: 'Supply contract', description: null, departmentId: 'dp', departmentNameEn: 'Finance', departmentNameTh: 'การเงิน',
  typeId: 't', typeNameEn: 'Contract', typeNameTh: 'สัญญา', status: 'AwaitingSignatures', classification: 'Confidential', signatureMethod: 'Physical', provenance: 'Registered',
  documentDate: null, dueDate: null, createdAt: '2026-11-03T07:32:08Z', creatorId: 'c', creatorDisplayName: 'Pim S.', ownerId: 'o', ownerDisplayName: 'Nok T.', tags: [],
  concurrencyToken: 9, typeElectronicSigningEligible: false, verificationState: 'None', currentCustodian: null, currentPaperLocation: null,
  permissions: { canManageAccess: true, canAddVersion: true, canConfirm: false, canRequestExclusion: false },
  versions: [{ id: 'v1', number: 1, createdAt: '2026-11-03T07:32:08Z', createdByDisplayName: 'Pim S.', manifestSha256: 'a'.repeat(64),
    files: [{ id: 'f1', originalFilename: 'contract.pdf', sizeBytes: 20480, sha256: 'b'.repeat(64), pageCount: 2, hasExtractableText: true, role: 'BasePdf' }] }],
  ...over,
})
const physical = (over: Partial<PhysicalView> = {}): PhysicalView => ({
  expectedSignatories: [{ id: 's1', kind: 'External', userId: null, displayName: 'Somchai P.', externalOrganisation: 'Acme Co.', position: null },
    { id: 's2', kind: 'User', userId: 'u2', displayName: 'Nok T.', externalOrganisation: null, position: 'Finance manager' }],
  submissions: [], verifications: [], importFacts: null, custody: [], canEditSignatories: true, canSubmit: true, canVerify: false,
  verifyBlockedReason: null, canRecordCustody: true, checkKeys: ['all_pages_present', 'matches_registered_original', 'legible', 'no_unexplained_changes'], ...over,
})

let doc: DocumentDetail
let phys: PhysicalView
let posts: { path: string; body: unknown }[]
let actions: unknown[]

beforeEach(async () => {
  await i18n.changeLanguage('en')
  doc = detail(); phys = physical(); posts = []; actions = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const u = new URL(url, 'http://x')
    const p = u.pathname
    if (p.endsWith('/antiforgery')) return json({ token: 'x' })
    if (init?.method === 'POST') {
      posts.push({ path: p, body: init.body instanceof FormData ? Object.fromEntries(init.body.entries()) : JSON.parse(init.body as string) })
      return json({ verificationId: 'v', submissionId: 'sub', scanFileId: 'scan' }, p.endsWith('signed-scans') ? 201 : 200)
    }
    if (p.endsWith('/documents/by-reference/DOC-2026-000042')) return json({ id: 'd1' })
    if (p.includes('/documents/by-reference/')) return json({ type: 'not_found' }, 404)
    if (p.endsWith('/physical')) return json(phys)
    if (p.endsWith('/expected-signatories')) return json(phys.expectedSignatories)
    if (p.endsWith('/my/actions')) return json({ items: actions, truncated: false })
    if (p.endsWith('/activity')) return json([])
    if (p.endsWith('/access')) return json({ policy: [], grants: [], exclusions: [], exclusionCount: 0, canManage: true })
    if (p.endsWith('/documents/d1')) return json(doc)
    return json({ type: 'not_found' }, 404)
  }))
})
afterEach(() => vi.unstubAllGlobals())

function mount(path: string) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/" element={<MyActionsPage />} />
          <Route path="/documents/:id" element={<DocumentDetailPage />} />
          <Route path="/documents/:id/verify" element={<VerifyScanPage />} />
          <Route path="/documents/:id/cover-sheet" element={<CoverSheetPage />} />
          <Route path="/r/:reference" element={<ReferencePage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>)
}

describe('Paper signing card', () => {
  it('waiting for signatures: shows progress, the cover sheet and the upload as the next step', async () => {
    mount('/documents/d1')
    expect(await screen.findByRole('heading', { name: 'Paper signing' })).toBeInTheDocument()
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent('Signed on paper')
    expect(screen.getByRole('link', { name: /Print cover sheet/ })).toHaveAttribute('href', '/documents/d1/cover-sheet')
    expect(await screen.findByText('Somchai P.')).toBeInTheDocument()
    const user = userEvent.setup()
    const upload = screen.getByRole('button', { name: /Upload signed scan/ })
    expect(upload).toBeDisabled()
    await user.upload(screen.getByLabelText('Signed scan (PDF)'), new File(['%PDF-1.7'], 'scan.pdf', { type: 'application/pdf' }))
    await user.click(upload)
    await vi.waitFor(() => expect(posts.some((x) => x.path.endsWith('/signed-scans'))).toBe(true))
    expect(posts.find((x) => x.path.endsWith('/signed-scans'))!.body).toMatchObject({ expectedVersion: '9' })
  })

  it('waiting for check: the uploader is told another admin must check it', async () => {
    doc = detail({ status: 'AwaitingVerification' })
    phys = physical({ canSubmit: false, verifyBlockedReason: 'second_checker_required' })
    mount('/documents/d1')
    expect(await screen.findByText(/another administrator needs to check it/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Check the scan' })).toBeNull()
  })

  it('returned: shows the reason and offers a corrected upload', async () => {
    doc = detail({ status: 'ReturnedForCorrection' })
    phys = physical({ verifications: [{ id: 'v1', submissionId: 'sub1', checkerId: 'm', checkerDisplayName: 'Mai P.', checkedAt: '2026-11-04T03:00:00Z', outcome: 'Returned',
      checks: {}, signatories: [], custodian: null, location: null, reason: 'Page 2 signature missing', verifiedByUploader: false }] })
    mount('/documents/d1')
    await screen.findAllByText(/Page 2 signature missing/)
    expect(document.querySelector('.paper-panel .banner')).toHaveTextContent('Returned for correction: Page 2 signature missing')
    expect(screen.getByRole('button', { name: /Upload corrected scan/ })).toBeInTheDocument()
  })

  it('imported, not verified: says so and shows unknown facts as Unknown', async () => {
    doc = detail({ status: 'Completed', signatureMethod: 'AlreadySigned', provenance: 'Imported', verificationState: 'NotVerified', currentCustodian: 'Records room', currentPaperLocation: 'Box 12' })
    phys = physical({ expectedSignatories: [], canVerify: true, canSubmit: false,
      importFacts: { signatoriesUnknown: true, statedSignatories: [], signingDate: null, signingDateUnknown: true, custodian: 'Records room', location: 'Box 12' } })
    mount('/documents/d1')
    expect(await screen.findByText(/Imported — not verified/)).toBeInTheDocument()
    expect(screen.getByText('Records room · Box 12')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Paper signing' })).getAllByText('Unknown')).toHaveLength(2)   // signing date and signers
    expect(screen.queryByRole('heading', { name: 'Who needs to sign' })).toBeNull()
  })
})

describe('Check the signed scan', () => {
  beforeEach(() => {
    doc = detail({ status: 'AwaitingVerification', currentCustodian: 'Nok T.', currentPaperLocation: 'Cabinet 2' })
    phys = physical({ canVerify: true, canSubmit: false, submissions: [{ id: 'sub1', versionId: 'v1', versionNumber: 1, scanFileId: 'scan1', originalFilename: 'scan.pdf',
      sha256: null, sizeBytes: 1, submittedBy: 'n', submittedByDisplayName: 'Nok T.', submittedAt: '2026-11-04T02:00:00Z' }] })
  })

  it('Mark verified stays disabled until every check is ticked and every signer is marked signed', async () => {
    mount('/documents/d1/verify')
    const user = userEvent.setup()
    expect(await screen.findByText(/visual check/)).toBeInTheDocument()
    expect(document.querySelectorAll('object')).toHaveLength(2)
    const mark = screen.getByRole('button', { name: /Mark verified/ })
    expect(mark).toBeDisabled()
    for (const c of screen.getAllByRole('checkbox')) await user.click(c)
    expect(mark).toBeDisabled()
    const signed = screen.getAllByRole('radio', { name: 'Signed' })
    await user.click(signed[0])
    expect(mark).toBeDisabled()
    await user.click(signed[1])
    await user.type(screen.getAllByLabelText(/Date written by the signature/)[0], '2026-11-02')
    expect(mark).toBeEnabled()
    await user.click(mark)
    await vi.waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0].body).toMatchObject({ submissionId: 'sub1', outcome: 'Verified', custodian: 'Nok T.', location: 'Cabinet 2', expectedVersion: 9,
      signatories: [{ expectedSignatoryId: 's1', present: true, statedDate: '2026-11-02' }, { expectedSignatoryId: 's2', present: true, statedDate: null }] })
  })

  it('returning needs a reason and sends it', async () => {
    mount('/documents/d1/verify')
    const user = userEvent.setup()
    const back = await screen.findByRole('button', { name: /Return for correction/ })
    expect(back).toBeDisabled()
    await user.type(screen.getByLabelText('What needs to be corrected'), 'Page 2 is missing')
    await user.click(back)
    await vi.waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0].body).toMatchObject({ outcome: 'Returned', reason: 'Page 2 is missing' })
  })
})

describe('Cover sheet and QR link', () => {
  it('prints the reference, signers and a QR code holding only the sign-in link', async () => {
    mount('/documents/d1/cover-sheet')
    expect(await screen.findByRole('heading', { name: 'Paper signing cover sheet' })).toBeInTheDocument()
    const qr = screen.getByRole('img', { name: /DOC-2026-000042/ })
    expect(qr.getAttribute('data-qr-text')).toBe(`${window.location.origin}/r/DOC-2026-000042`)
    expect(await screen.findByText(/Somchai P\. · Acme Co\./)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Print/ })).toBeInTheDocument()
  })

  it('the QR link opens the document, or the standard not-found page', async () => {
    mount('/r/DOC-2026-000042')
    expect(await screen.findByRole('heading', { name: 'Supply contract' })).toBeInTheDocument()
  })

  it('an unknown or hidden reference shows not found', async () => {
    mount('/r/DOC-1999-000001')
    expect(await screen.findByRole('heading', { name: /page not found/i })).toBeInTheDocument()
  })
})

describe('My actions', () => {
  it('opens on the first tab with work and links straight to the check', async () => {
    actions = [{ kind: 'verify_scan', documentId: 'd1', reference: 'DOC-2026-000042', title: 'Supply contract', createdAt: '2026-11-04T02:00:00Z',
      requestId: null, reason: null, requestedByDisplayName: null, targetUserDisplayName: null }]
    mount('/')
    expect(await screen.findByRole('tab', { name: /To check/, selected: true })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Check the scan' })).toHaveAttribute('href', '/documents/d1/verify')
  })
})
