import { test, expect, type Page } from '@playwright/test'
import { readFileSync } from 'node:fs'

const fixture = readFileSync(new URL('./fixtures/synthetic.pdf', import.meta.url))

/** Unique bytes per call (a comment after %%EOF) so repeated runs never collide on content. */
const uniquePdf = () => Buffer.concat([fixture, Buffer.from(`%run-${Date.now()}-${Math.random()}\n`)])

async function loginAs(page: Page, key: string) {
  await page.goto('/')
  const users = await (await page.request.get('/api/v1/dev/users')).json()
  const u = users.find((x: { key: string }) => x.key === key)
  expect(u, `dev user ${key}`).toBeTruthy()
  const r = await page.request.post('/api/v1/dev/login', { data: { userId: u.id } })
  expect(r.ok()).toBe(true)
  await page.goto('/')
}

test.beforeEach(async ({ page }) => {
  // Stable English labels; the app defaults to Thai.
  await page.addInitScript(() => { try { localStorage.setItem('bpl.lang', 'en') } catch { /* ignore */ } })
})

async function searchRegister(page: Page, title: string) {
  await page.goto('/register')
  await page.getByRole('searchbox', { name: 'Search the register' }).fill(title)
}

test('register, confirm, exclude a VP, share with an employee, download', async ({ page }) => {
  const title = `E2E memo ${Date.now()}`

  // 1. Creator registers a synthetic PDF through the form and lands on the detail page.
  await loginAs(page, 'creator')
  await page.goto('/register/new')
  await page.setInputFiles('input[type=file]', { name: 'synthetic.pdf', mimeType: 'application/pdf', buffer: uniquePdf() })
  await page.getByLabel('Title', { exact: true }).fill(title)
  await page.getByLabel('Document type').selectOption({ label: 'Internal memo' })
  await page.getByLabel('Document date', { exact: true }).fill('2026-10-31')
  await page.locator('#rd-class-GeneralInternal').check()
  await page.getByRole('button', { name: 'Submit for confirmation' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await expect(page).toHaveURL(/\/documents\/[0-9a-f-]{36}$/)
  const docUrl = page.url()

  // 2. Department administrator confirms the draft, then excludes vp-excluded in the Access tab.
  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  // D-034: internal memos may be e-signed, so a method must be ticked. Electronic needs a signing route (Stage 3, covered in
  // stage3.spec.ts); this scenario is about the register and access, so it uses paper with one outside signer.
  await page.getByRole('radio', { name: 'Physical' }).check()
  await page.getByLabel('Someone outside the company').check()
  await page.getByLabel('Name', { exact: true }).fill('Somchai P.')
  await page.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(page.locator('.signer-list')).toContainText('Somchai P.')
  await page.getByRole('button', { name: 'Confirm and register' }).click()
  await expect(page.getByRole('heading', { name: 'Confirm this draft' })).toHaveCount(0)

  await page.getByRole('tab', { name: 'Access' }).click()
  const addForm = page.locator('form[aria-labelledby="add-access-h"]')
  await addForm.getByLabel('Person, role or group').fill('Kanya')
  await addForm.getByRole('button', { name: /Kanya R\./ }).click()
  await addForm.getByLabel('Exclude (deny access)').check()
  await addForm.getByLabel(/Reason/).fill('e2e exclusion')
  await addForm.getByRole('button', { name: 'Exclude', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Excluded' }).locator('xpath=following-sibling::ul[1]')).toContainText('Kanya R.')

  // 3. Grant an employee through the same UI.
  await addForm.getByLabel('Person, role or group').fill('Krit')
  await addForm.getByRole('button', { name: /Krit W\./ }).click()
  await addForm.getByLabel('Share (allow access)').check()
  await addForm.getByRole('button', { name: 'Share', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Shared with' }).locator('xpath=following-sibling::ul[1]')).toContainText('Krit W.')

  // 4. The employee finds it by search and downloads it (HTTP 200).
  await loginAs(page, 'employee')
  await searchRegister(page, title)
  await expect(page.getByRole('link', { name: new RegExp(title) }).first()).toBeVisible()
  await page.goto(docUrl)
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  const link = page.getByRole('link', { name: 'Download', exact: true }).first()
  const href = await link.getAttribute('href')
  expect(href).toContain('disposition=attachment')
  // A link with the download attribute produces a browser download, not a page response: check both the click and the HTTP status.
  const [download] = await Promise.all([page.waitForEvent('download'), link.click()])
  expect(download.suggestedFilename()).toMatch(/\.pdf$/i)
  const response = await page.request.get(href!)
  expect(response.status()).toBe(200)
  expect(response.headers()['content-type']).toContain('pdf')
  expect(response.headers()['content-disposition']).toContain('attachment')
  expect((await response.body()).subarray(0, 5).toString()).toBe('%PDF-')

  // 5. The excluded VP sees nothing in search and a not-found page at the detail URL.
  await loginAs(page, 'vp-excluded')
  await searchRegister(page, title)
  await expect(page.getByRole('heading', { name: 'No documents found' })).toBeVisible()
  await expect(page.getByText(title)).toHaveCount(0)
  await page.goto(docUrl)
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible()

  // 6. The managing director can open it.
  await loginAs(page, 'md')
  await page.goto(docUrl)
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
})
