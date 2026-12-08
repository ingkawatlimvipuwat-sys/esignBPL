import { test, expect, type Page } from '@playwright/test'
import { readFileSync } from 'node:fs'

const fixture = readFileSync(new URL('./fixtures/synthetic.pdf', import.meta.url))
const uniquePdf = () => Buffer.concat([fixture, Buffer.from(`%run-${Date.now()}-${Math.random()}\n`)])

async function loginAs(page: Page, key: string) {
  await page.goto('/')
  const users = await (await page.request.get('/api/v1/dev/users')).json()
  const u = users.find((x: { key: string }) => x.key === key)
  expect(u, `dev user ${key}`).toBeTruthy()
  expect((await page.request.post('/api/v1/dev/login', { data: { userId: u.id } })).ok()).toBe(true)
  await page.goto('/')
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => { try { localStorage.setItem('bpl.lang', 'en') } catch { /* ignore */ } })
})

async function uploadScan(page: Page, button: string) {
  await page.getByLabel('Signed scan (PDF)').setInputFiles({ name: 'signed.pdf', mimeType: 'application/pdf', buffer: uniquePdf() })
  await page.getByRole('button', { name: button }).click()
  await expect(page.getByRole('heading', { name: 'Paper signing' })).toBeVisible()
}

async function openCheck(page: Page, title: string) {
  await page.goto('/')
  await page.getByRole('tab', { name: /To check/ }).click()
  await page.getByRole('listitem').filter({ hasText: title }).getByRole('link', { name: 'Check the scan' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Check the signed scan' })).toBeVisible()
}

test('paper signing: signers, cover sheet, scan, return, corrected scan, verify', async ({ page }) => {
  const title = `E2E contract ${Date.now()}`

  // 1. Creator registers a contract and lists a colleague and an outside signer.
  await loginAs(page, 'creator')
  await page.goto('/register/new')
  await page.setInputFiles('input[type=file]', { name: 'contract.pdf', mimeType: 'application/pdf', buffer: uniquePdf() })
  await page.getByLabel('Title', { exact: true }).fill(title)
  await page.getByLabel('Document type').selectOption({ label: 'Contract' })
  await page.getByLabel('Document date', { exact: true }).fill('2026-11-01')
  await page.locator('#rd-class-Confidential').check()
  await page.getByRole('button', { name: 'Submit for confirmation' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  const docUrl = page.url()
  const reference = (await page.locator('nav.focusbar [aria-current="page"]').textContent())!.trim()

  const paper = page.getByRole('region', { name: 'Paper signing' })
  await paper.getByRole('searchbox', { name: 'Search by name' }).fill('Nok')
  await paper.getByRole('button', { name: /Nok T\./ }).click()
  await paper.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(paper.locator('.signer-list')).toContainText('Nok T.')
  await paper.getByRole('button', { name: 'Add a signer' }).click()
  await paper.getByLabel('Someone outside the company').check()
  await paper.getByLabel('Name', { exact: true }).fill('Somchai P.')
  await paper.getByLabel('Organisation (optional)').fill('Acme Supplies Co.')
  await paper.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(paper.locator('.signer-list')).toContainText('Somchai P.')

  // 2. Department admin confirms (contracts are paper-only, so there is no method choice) and prints the cover sheet.
  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  await expect(page.getByText(/This document type is signed on paper only/)).toBeVisible()
  await page.getByRole('button', { name: 'Confirm and register' }).click()
  await expect(page.getByText('Waiting for signatures').first()).toBeVisible()
  await page.getByRole('link', { name: 'Print cover sheet' }).click()
  await expect(page.getByRole('heading', { name: 'Paper signing cover sheet' })).toBeVisible()
  const origin = new URL(page.url()).origin
  await expect(page.locator('svg.qr')).toHaveAttribute('data-qr-text', `${origin}/r/${reference}`)
  await expect(page.getByText('Somchai P. · Acme Supplies Co.')).toBeVisible()

  // 3. The admin uploads the signed scan; uploading alone does not verify it, and they cannot check their own upload.
  await page.goto(docUrl)
  await uploadScan(page, 'Upload signed scan')
  await expect(page.getByText(/another administrator needs to check it/)).toBeVisible()

  // 4. A second admin returns it for correction.
  await loginAs(page, 'fin-admin-2')
  await openCheck(page, title)
  await page.getByLabel('What needs to be corrected').fill('Somchai has not signed page 2')
  await page.getByRole('button', { name: 'Return for correction' }).click()
  await expect(page.getByText('Returned for correction: Somchai has not signed page 2')).toBeVisible()

  // 5. The admin uploads a corrected scan; the second admin verifies it.
  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  await uploadScan(page, 'Upload corrected scan')
  await loginAs(page, 'fin-admin-2')
  await openCheck(page, title)
  const mark = page.getByRole('button', { name: 'Mark verified' })
  await expect(mark).toBeDisabled()
  for (const c of await page.getByRole('checkbox').all()) await c.check()
  for (const r of await page.getByRole('radio', { name: 'Signed' }).all()) await r.check()
  await page.getByLabel('Who holds the paper original').fill('Nok T.')
  await page.getByLabel('Where it is kept').fill('Finance cabinet 2')
  await mark.click()
  await expect(page.locator('.paper-panel > p').filter({ hasText: /Verified by Mai P\./ })).toBeVisible()
  await expect(page.getByText('Nok T. · Finance cabinet 2')).toBeVisible()
  await page.getByText('Paper record (scans and checks)').click()
  await expect(page.getByRole('link', { name: /Scan 1/ })).toBeVisible()
  await expect(page.getByRole('link', { name: /Scan 2/ })).toBeVisible()

  // 6. The QR link opens the document for allowed people and shows not-found for others.
  await page.goto(`/r/${reference}`)
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await loginAs(page, 'legal-employee')
  await page.goto(`/r/${reference}`)
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible()
})
