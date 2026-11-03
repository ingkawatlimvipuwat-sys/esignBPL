import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import { RegisterDocumentPage } from './RegisterDocumentPage'

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'content-type': status >= 400 ? 'application/problem+json' : 'application/json' } })
const me = { id: 'u1', displayName: 'Pim S.', capabilities: [], adminDepartmentIds: [], memberDepartmentIds: ['d1'] }
const departments = [
  { id: 'd1', code: 'FIN', nameEn: 'Finance', nameTh: 'การเงิน', isActive: true },
  { id: 'd2', code: 'LEG', nameEn: 'Legal', nameTh: 'กฎหมาย', isActive: true },
]
const types = [{ id: 't1', key: 'memo', nameEn: 'Internal memo', nameTh: 'บันทึกข้อความ', isActive: true }]

let postResponses: Response[]
let posts: { headers: Headers; body: FormData }[]

beforeEach(async () => {
  await i18n.changeLanguage('en')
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
    expect(await screen.findByText(/document date is required/i)).toBeInTheDocument()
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
    postResponses.push(json({ type: 'upload_rejected', reason: 'active_content' }, 422))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/scripts or active content/i)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText('detail page')).toBeInTheDocument()
    expect(posts).toHaveLength(2)
    const key = posts[0].headers.get('Idempotency-Key')
    expect(key).toBeTruthy()
    expect(posts[1].headers.get('Idempotency-Key')).toBe(key)
    const meta = JSON.parse(posts[1].body.get('metadata') as string)
    expect(meta).toMatchObject({ title: 'Travel memo', departmentId: 'd1', typeId: 't1', documentDate: null, documentDateUnknown: true,
      classification: 'Confidential', signatureMethod: 'AlreadySigned', provenance: 'Imported' })
  })

  it('maps 413, field validation errors and a scanner outage to messages', async () => {
    const user = userEvent.setup()
    renderPage()
    await fillValid(user)
    postResponses.push(json({ type: 'payload_too_large' }, 413))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/file is too large/i)).toBeInTheDocument()
    postResponses.push(json({ type: 'validation_error', errors: { title: ['invalid'] } }, 422))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/title is empty, too long/i)).toBeInTheDocument()
    postResponses.push(json({ type: 'scanner_unavailable' }, 503))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/file scanning is not available/i)).toBeInTheDocument()
  })

  it('rejects a non-PDF file before sending', async () => {
    const user = userEvent.setup({ applyAccept: false })
    renderPage()
    await user.upload(screen.getByLabelText(/PDF file/), new File(['x'], 'notes.txt', { type: 'text/plain' }))
    await user.click(screen.getByRole('button', { name: /submit/i }))
    expect(await screen.findByText(/not a PDF/i)).toBeInTheDocument()
    expect(posts).toHaveLength(0)
  })
})
