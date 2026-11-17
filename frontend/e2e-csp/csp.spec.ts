import { test, expect } from '@playwright/test'
import { readFileSync } from 'node:fs'
test('pdf.js viewer and spot placer work under the production CSP', async ({ page }) => {
  const fixture = readFileSync(new URL('./fixtures/synthetic.pdf', import.meta.url))
  const problems: string[] = []
  page.on('console', (m) => { if (m.type() === 'error' || /Content Security Policy|Refused to/i.test(m.text())) problems.push(m.text().slice(0, 400)) })
  page.on('pageerror', (e) => problems.push('pageerror ' + e.message))
  await page.addInitScript(() => { try { localStorage.setItem('bpl.lang', 'en') } catch {} })
  const login = async (key: string) => { await page.goto('/'); const users = await (await page.request.get('/api/v1/dev/users')).json(); await page.request.post('/api/v1/dev/login', { data: { userId: users.find((x: { key: string }) => x.key === key).id } }); await page.goto('/') }
  await login('creator')
  await page.goto('/register/new')
  await page.setInputFiles('input[type=file]', { name: 'm.pdf', mimeType: 'application/pdf', buffer: Buffer.concat([fixture, Buffer.from('%' + Date.now())]) })
  await page.getByLabel('Title', { exact: true }).fill('CSP check ' + Date.now())
  await page.getByLabel('Document type').selectOption({ label: 'Internal memo' })
  await page.getByLabel('Document date', { exact: true }).fill('2026-11-01')
  await page.locator('#rd-class-Confidential').check()
  await page.getByRole('button', { name: 'Submit for confirmation' }).click()
  await expect(page.getByRole('heading', { level: 1 })).toContainText('CSP check')
  const url = page.url()
  await login('fin-admin'); await page.goto(url)
  await page.getByLabel('Electronic', { exact: true }).check()
  const stage = page.locator('.route-draft .route-stage').last()
  await stage.getByRole('button', { name: 'Add a person' }).click()
  await stage.getByRole('searchbox', { name: 'Find a person' }).fill('Krit')
  await stage.getByRole('button', { name: /Krit W\./ }).click()
  await page.getByRole('button', { name: 'Save signers' }).click()
  await page.locator('.route-draft').getByRole('button', { name: 'Place signature' }).click()
  const first = page.getByRole('dialog').locator('.pdf-page[data-page="1"]')
  await expect(first.locator('canvas')).toBeVisible()
  // the canvas really has ink on it (the page text was drawn)
  const inked = await first.locator('canvas').evaluate((c: HTMLCanvasElement) => { const d = c.getContext('2d')!.getImageData(0, 0, c.width, c.height).data; let n = 0; for (let i = 0; i < d.length; i += 4) if (d[i] < 128 && d[i + 3] > 0) n++; return n })
  expect(inked).toBeGreaterThan(50)
  const box = (await first.boundingBox())!
  await page.mouse.click(box.x + box.width * 0.5, box.y + 150)
  const spot = page.getByTestId('spot')
  await expect(spot).toBeVisible()
  const sb = (await spot.boundingBox())!
  expect(sb.width).toBeGreaterThan(box.width * 0.2)                // the box got its size: CSSOM styles are allowed by the policy
  await page.getByRole('dialog').getByRole('button', { name: 'Save spot' }).click()
  await expect(page.getByText(/spot on page 1/)).toBeVisible()
  console.log('PROBLEMS', JSON.stringify(problems))
  expect(problems.filter((p) => /Content Security Policy|Refused to/i.test(p))).toEqual([])
})
