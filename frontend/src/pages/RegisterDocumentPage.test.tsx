import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import { RegisterDocumentPage } from './RegisterDocumentPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': status >= 400 ? 'application/problem+json' : 'application/json' } })
const baseMe = { id: 'u1', displayName: 'Pim S.', capabilities: [] as string[], adminDepartmentIds: [] as string[], memberDepartmentIds: ['d1'] }
let me = baseMe
const departments = [
  { id: 'd1', code: 'FIN', nameEn: 'Finance', nameTh: 'การเงิน', isActive: true },
  { id: 'd2', code: 'LEG', nameEn: 'Legal', nameTh: 'กฎหมาย', isActive: true },
]
const types = [{ id: 't1', key: 'memo', nameEn: 'Internal memo', nameTh: 'บันทึกข้อความ', isActive: true }]

let postResponses: Response[]
let posts: { headers: Headers; body: FormData }[]

beforeEach(async () => {
  await i18n.changeLanguage('en')
  me = { ...baseMe }
  postResponses = []
  posts = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (url.includes('/antiforgery')) return json({ token: 'x' })
    if (init?.method === 'POST') {
      posts.push({ headers: new Headers(init.headers), body: init.body as FormData })
      return postResponses.shift() ?? json({ id: 'doc1', reference: 'DOC-2026-000001' }, 201)
    }
    if (url.includes('/me')) return json(me)
    if (url.includes('/departments')) return json(departments)
    if (url.includes('/document-types')) return json(types)
    return json({})
  }))
})
afterEach(() => vi.unstubAllGlobals())

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={['/register/new']}>
        <Routes>
          <Route path="/register/new" element={<RegisterDocumentPage />} />
          <Route path="/documents/:id" element={<p>detail page</p>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

async function fillValid(user: ReturnType<typeof userEvent.setup>) {
  await user.upload(screen.getByLabelText(/PDF file/), new File(['%PDF-1.4'], 'memo.pdf', { type: 'application/pdf' }))
  await user.type(screen.getByLabelText('Title'), 'Travel memo')
  await user.selectOptions(await screen.findByLabelText('Department'), 'd1')
  await user.selectOptions(screen.getByLabelText('Document type'), 't1')
  await user.click(screen.getByRole('checkbox', { name: /date is unknown/i }))
  await user.click(screen.getByRole('radio', { name: 'Confidential' }))
}

describe('RegisterDocumentPage', () => {
  it('requires an explicit choice when the document date is unknown', async () => {
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/document date is required/i)).length).toBeGreaterThan(0)
    await userEvent.click(screen.getByRole('checkbox', { name: /date is unknown/i }))
    expect(screen.queryByText(/document date is required/i)).toBeNull()
  })

  it('states that classification does not change access', async () => {
    renderPage()
    expect(await screen.findByText(/does not change who can access/i)).toBeInTheDocument()
  })

  it('limits departments to the user\'s own and offers only Stage 1 signing methods', async () => {
    renderPage()
    const select = await screen.findByLabelText('Department')
    await waitFor(() => expect(screen.getByRole('option', { name: 'Finance' })).toBeInTheDocument())
    expect(select).not.toHaveTextContent('Legal')
    expect(screen.getByRole('radio', { name: /Not decided yet/ })).toBeChecked()
    expect(screen.getByRole('radio', { name: /Already signed/ })).toBeInTheDocument()
    expect(screen.queryByRole('radio', { name: /Electronic|Physical/ })).toBeNull()
  })

  it('submits multipart with an Idempotency-Key reused on retry, then opens the document', async () => {
    const user = userEvent.setup()
    renderPage()
    await fillValid(user)
    await user.click(screen.getByRole('radio', { name: /Already signed/ }))
    // Import facts are required; clicking submit without them shows the unknown-or-known messages and sends nothing.
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/Signing date unknown/)).length).toBeGreaterThan(0)
    expect(posts).toHaveLength(0)
    await user.click(screen.getByRole('checkbox', { name: 'Signing date unknown' }))
    await user.type(screen.getByLabelText(/Who signed/), 'Prasert W.{enter}Acme director')
    await user.type(screen.getByLabelText('Who holds the paper original'), 'Records room')
    await user.type(screen.getByLabelText('Where it is kept'), 'Box 12')
    postResponses.push(json({ type: 'upload_rejected', reason: 'active_content' }, 422))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/scripts or active content/i)).length).toBeGreaterThan(0)
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText('detail page')).toBeInTheDocument()
    expect(posts).toHaveLength(2)
    const key = posts[0].headers.get('Idempotency-Key')
    expect(key).toBeTruthy()
    expect(posts[1].headers.get('Idempotency-Key')).toBe(key)
    const meta = JSON.parse(posts[1].body.get('metadata') as string)
    expect(meta).toMatchObject({ title: 'Travel memo', departmentId: 'd1', typeId: 't1', documentDate: null, documentDateUnknown: true,
      classification: 'Confidential', signatureMethod: 'AlreadySigned', provenance: 'Imported',
      importFacts: { signingDate: null, signingDateUnknown: true, statedSignatories: ['Prasert W.', 'Acme director'], signatoriesUnknown: false, custodian: 'Records room', location: 'Box 12' } })
  })

  it('maps 413, field validation errors and a scanner outage to messages', async () => {
    const user = userEvent.setup()
    renderPage()
    await fillValid(user)
    postResponses.push(json({ type: 'payload_too_large' }, 413))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/file is too large \(maximum 25 MB\)/i)).length).toBeGreaterThan(0)
    postResponses.push(json({ type: 'validation_error', errors: { title: ['invalid'] } }, 422))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/title is empty, too long/i)).length).toBeGreaterThan(0)
    postResponses.push(json({ type: 'scanner_unavailable' }, 503))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/file scanning is not available/i)).length).toBeGreaterThan(0)
  })

  it('rejects a non-PDF file before sending', async () => {
    const user = userEvent.setup({ applyAccept: false })
    renderPage()
    await user.upload(screen.getByLabelText(/PDF file/), new File(['x'], 'notes.txt', { type: 'text/plain' }))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect((await screen.findAllByText(/not a PDF/i)).length).toBeGreaterThan(0)
    expect(posts).toHaveLength(0)
  })

  it('keeps the Idempotency-Key and links to the existing document on 409 idempotency_key_reused', async () => {
    const user = userEvent.setup()
    renderPage()
    await fillValid(user)
    postResponses.push(json({ type: 'upload_rejected', reason: 'malformed' }, 422))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    await screen.findAllByText(/damaged or unreadable/i)
    postResponses.push(json({ type: 'idempotency_key_reused', id: 'doc9', reference: 'DOC-2026-000009' }, 409))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/already registered as DOC-2026-000009/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open it' })).toHaveAttribute('href', '/documents/doc9')
    expect(posts[1].headers.get('Idempotency-Key')).toBe(posts[0].headers.get('Idempotency-Key'))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(posts[2].headers.get('Idempotency-Key')).toBe(posts[0].headers.get('Idempotency-Key'))
  })

  it('falls back to My requests when the 409 carries no document', async () => {
    const user = userEvent.setup()
    renderPage()
    await fillValid(user)
    postResponses.push(json({ type: 'idempotency_key_reused' }, 409))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByRole('link', { name: 'Go to My requests' })).toHaveAttribute('href', '/requests')
  })

  it('offers all departments to records administrators', async () => {
    me = { ...baseMe, capabilities: ['RecordsAdministration'], memberDepartmentIds: [] }
    renderPage()
    await waitFor(() => expect(screen.getByRole('option', { name: 'Legal' })).toBeInTheDocument())
    expect(screen.getByRole('option', { name: 'Finance' })).toBeInTheDocument()
    expect(screen.getByText(/records administrator you can register/i)).toBeInTheDocument()
  })

  it('shows one error summary with links, moves focus to it, and wires aria-describedby', async () => {
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: /submit/i }))
    const summary = await screen.findByRole('alert')
    await waitFor(() => expect(summary).toHaveFocus())
    expect(within(summary).getByRole('link', { name: /Enter a title/ })).toBeInTheDocument()
    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.getByRole('checkbox', { name: /date is unknown/i })).toHaveAttribute('aria-describedby', 'rd-date-err')
    expect(screen.getByRole('group', { name: /Classification label/ }).getAttribute('aria-describedby')).toContain('rd-class-err')
  })
})
