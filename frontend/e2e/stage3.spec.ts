import { test, expect, type Page } from '@playwright/test'
import { readFileSync } from 'node:fs'

const fixture = readFileSync(new URL('./fixtures/synthetic.pdf', import.meta.url))
const uniquePdf = () => Buffer.concat([fixture, Buffer.from(`%run-${Date.now()}-${Math.random()}\n`)])
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1280, height: 900 }

async function loginAs(page: Page, key: string) {
  await page.goto('/')
  const users = await (await page.request.get('/api/v1/dev/users')).json()
  const u = users.find((x: { key: string }) => x.key === key)
  expect(u, `dev user ${key}`).toBeTruthy()
  expect((await page.request.post('/api/v1/dev/login', { data: { userId: u.id } })).ok()).toBe(true)
  await page.goto('/')
}

/** Set E2E_SHOTS to a directory to keep pictures of the main screens. */
async function shot(page: Page, name: string) {
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/${name}.png`, fullPage: false })
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => { try { localStorage.setItem('bpl.lang', 'en') } catch { /* ignore */ } })
})

/** Adds a person to the last stage of the route builder. */
async function addPerson(page: Page, search: string, name: RegExp) {
  const stage = page.locator('.route-draft .route-stage').last()
  await stage.getByRole('button', { name: 'Add a person' }).click()
  await stage.getByRole('searchbox', { name: 'Find a person' }).fill(search)
  await stage.getByRole('button', { name }).click()
  await expect(stage.locator('.signer-list')).toContainText(name)
}

/** Places (or confirms) every signature spot that still needs it, by tapping the first page. */
async function placeAllSpots(page: Page, scope: string) {
  const buttons = page.locator(scope).getByRole('button', { name: 'Place signature' })
  await expect(buttons.first()).toBeVisible()
  for (let i = 0, left = await buttons.count(); left > 0 && i < 10; i++, left--) {
    await buttons.first().click()
    const dialog = page.getByRole('dialog')
    const first = dialog.locator('.pdf-page[data-page="1"]')
    await expect(first.locator('canvas')).toBeVisible()
    const box = (await first.boundingBox())!
    await page.mouse.click(box.x + box.width * 0.3 + i * 12, box.y + Math.min(box.height * 0.3, 160) + i * 45)
    await expect(dialog.getByTestId('spot')).toBeVisible()
    if (i === 0) await shot(page, `placer-${scope.replace(/\W/g, '')}`)
    await dialog.getByRole('button', { name: 'Save spot' }).click()
    await expect(dialog).toBeHidden()
    await expect(buttons).toHaveCount(left - 1)        // the list has caught up with the saved spot
  }
}

/** Draws a zig-zag on the signature pad with the mouse. */
async function drawSignature(page: Page) {
  const pad = page.getByRole('img', { name: /Signature pad/ })
  await pad.scrollIntoViewIfNeeded()
  const b = (await pad.boundingBox())!
  await page.mouse.move(b.x + b.width * 0.15, b.y + b.height * 0.5)
  await page.mouse.down()
  for (let i = 1; i <= 20; i++) await page.mouse.move(b.x + b.width * (0.15 + 0.035 * i), b.y + b.height * (0.5 + 0.25 * Math.sin(i)), { steps: 2 })
  await page.mouse.up()
}

/** From "My actions" on a phone: read, sign, draw, confirm. Leaves the browser on the confirm sheet, ready to press Sign. */
async function goToConfirm(page: Page, key: string, title: string) {
  await page.setViewportSize(PHONE)
  await loginAs(page, key)
  await page.getByRole('tab', { name: /To sign/ }).click()
  await page.getByRole('listitem').filter({ hasText: title }).getByRole('link', { name: 'Read and sign' }).click()
  await expect(page.locator('.pdf-page[data-page="1"] canvas')).toBeVisible()
  await expect(page.getByText('Your signature', { exact: true })).toBeVisible()        // the signer's own spot is marked
  await shot(page, `4-read-${key}`)
  await page.getByRole('button', { name: 'Sign', exact: true }).click()
  const next = page.getByRole('button', { name: 'Next' })
  await expect(next).toBeDisabled()                                                     // an empty pad cannot continue
  await drawSignature(page)
  await shot(page, `5-pad-${key}`)
  await next.click()
  await expect(page.getByRole('heading', { name: 'Check before you sign' })).toBeVisible()
  const sign = page.getByRole('button', { name: 'Sign', exact: true })
  await expect(sign).toBeDisabled()                                                     // intent not ticked yet
  await page.getByLabel('I intend to sign this document.').check()
  await shot(page, `6-confirm-${key}`)
}

async function signAs(page: Page, key: string, title: string) {
  await goToConfirm(page, key, title)
  await page.getByRole('button', { name: "Confirm it's you" }).click()
  await expect(page.getByText('Identity confirmed.')).toBeVisible()
  await page.getByRole('button', { name: 'Sign', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Signed' })).toBeVisible()
}

test('electronic signing: route, phone signing, lost connection, return, correction, re-sign, completion', async ({ page }) => {
  test.setTimeout(240_000)
  const title = `E2E memo ${Date.now()}`

  // 1. Creator registers a memo.
  await page.setViewportSize(DESKTOP)
  await loginAs(page, 'creator')
  await page.goto('/register/new')
  await page.setInputFiles('input[type=file]', { name: 'memo.pdf', mimeType: 'application/pdf', buffer: uniquePdf() })
  await page.getByLabel('Title', { exact: true }).fill(title)
  await page.getByLabel('Document type').selectOption({ label: 'Internal memo' })
  await page.getByLabel('Document date', { exact: true }).fill('2026-11-01')
  await page.locator('#rd-class-Confidential').check()
  await page.getByRole('button', { name: 'Submit for confirmation' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  const docUrl = page.url()

  // 2. Department admin chooses Electronic, lists the signers in two stages, places their spots and confirms.
  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  await page.getByLabel('Electronic', { exact: true }).check()
  await addPerson(page, 'Krit', /Krit W\./)
  await page.getByRole('button', { name: 'Add a stage' }).click()
  await addPerson(page, 'Wipa', /Wipa K\./)
  await addPerson(page, 'Prasert', /Prasert W\./)
  await page.getByRole('button', { name: 'Confirm and register' }).click()
  await expect(page.getByRole('alert')).toContainText(/signers/i)                       // nothing saved yet: cannot confirm
  await page.getByRole('button', { name: 'Save signers' }).click()
  await expect(page.getByText('3 people still need a signature spot.')).toBeVisible()
  await placeAllSpots(page, '.route-draft')
  await expect(page.getByText(/still need a signature spot/)).toBeHidden()
  await shot(page, '2-route-built')
  await page.getByRole('button', { name: 'Confirm and register' }).click()
  const routePanel = page.getByRole('region', { name: 'Electronic signing' })
  await expect(routePanel).toBeVisible()
  await expect(page.locator('.doc-head .chip[data-status="InProgress"]')).toBeVisible()
  await expect(routePanel).toContainText('Waiting for: Krit W.')
  await shot(page, '3-in-progress-admin')

  // 3. The MD is on the route but it is not their turn: no way to sign.
  await loginAs(page, 'md')
  await page.getByRole('tab', { name: /To sign/ }).click()
  await expect(page.getByRole('listitem').filter({ hasText: title })).toContainText('not yet your turn')
  await page.goto(docUrl)
  await expect(page.getByText('Assigned to you — not yet your turn.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Read and sign' })).toHaveCount(0)
  await page.goto(`${docUrl}/sign`)
  await expect(page.getByText('Assigned to you — not yet your turn.')).toBeVisible()

  // 4. First signer on a phone. The connection drops while signing: the screen says "not confirmed"; the retry signs exactly once.
  await goToConfirm(page, 'employee', title)
  await page.getByRole('button', { name: "Confirm it's you" }).click()
  await expect(page.getByText('Identity confirmed.')).toBeVisible()
  let dropped = 0
  await page.route('**/api/v1/documents/*/signatures', async (route) => {
    if (route.request().method() === 'POST' && dropped++ === 0) {
      await route.fetch().catch(() => undefined)     // the server records the signature...
      await route.abort('connectionfailed')          // ...but the answer never reaches the phone
    } else await route.continue()
  })
  await page.getByRole('button', { name: 'Sign', exact: true }).click()
  await expect(page.getByText(/the signature is not confirmed/)).toBeVisible()
  await shot(page, '7-not-confirmed')
  await expect(page.getByRole('heading', { name: 'Signed' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Try again' }).click()
  await expect(page.getByRole('heading', { name: 'Signed' })).toBeVisible()
  await page.unroute('**/api/v1/documents/*/signatures')
  const docId = docUrl.split('/').pop()!
  const evidence1 = await (await page.request.get(`/api/v1/documents/${docId}/signatures`)).json()
  expect(evidence1.items).toHaveLength(1)                                               // not two
  expect(evidence1.chainIntact).toBe(true)

  // 5. Stage 2 is open for both. The VP returns the document for correction.
  await page.setViewportSize(PHONE)
  await loginAs(page, 'vp')
  await page.goto(docUrl)
  const panel = page.getByRole('region', { name: 'Electronic signing' })
  await panel.getByText('Other options').click()
  await panel.getByRole('button', { name: 'Return for correction' }).click()
  await page.getByRole('dialog').getByLabel('Reason').fill('Total on page 1 is wrong')
  await page.getByRole('dialog').getByRole('button', { name: 'Return document' }).click()
  await expect(page.getByText(/Returned for correction by Wipa K\. \(VP\): Total on page 1 is wrong/)).toBeVisible()
  await shot(page, '8-returned-phone')

  // 6. The admin uploads a corrected version; the route restarts and every spot must be confirmed again.
  await page.setViewportSize(DESKTOP)
  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  await page.getByRole('button', { name: 'Add version' }).click()
  await page.locator('#addv-file').setInputFiles({ name: 'memo-v2.pdf', mimeType: 'application/pdf', buffer: uniquePdf() })
  await page.getByRole('button', { name: 'Upload version' }).click()
  await expect(page.getByText(/Version 2 was added/)).toBeVisible()
  await expect(panel.getByText('check the spot again').first()).toBeVisible()
  await placeAllSpots(page, '.route-panel')
  await expect(panel).toContainText('Waiting for: Krit W.')
  await panel.getByText('Earlier signing rounds').click()
  await expect(panel).toContainText('replaced by a corrected version')

  // 7. Everyone signs the corrected version; the last signature completes the document.
  await signAs(page, 'employee', title)
  await signAs(page, 'vp', title)
  await signAs(page, 'md', title)
  await expect(page.getByText('Everyone has signed. The final PDF is being made.')).toBeVisible()
  await page.getByRole('link', { name: 'Back to the document' }).click()
  await expect(page.locator('.doc-head .chip[data-status="Completed"]')).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('link', { name: 'Download signed PDF' })).toBeVisible()
  await shot(page, '9-completed-phone')
  const evidence2 = await (await page.request.get(`/api/v1/documents/${docId}/signatures`)).json()
  expect(evidence2.items.map((e: { versionNumber: number }) => e.versionNumber)).toEqual([1, 2, 2, 2])   // the old signature stays on the old version
  expect(evidence2.chainIntact).toBe(true)
  const detail = await (await page.request.get(`/api/v1/documents/${docId}`)).json()
  const finalPdf = detail.versions.find((v: { number: number }) => v.number === 2).files.find((f: { role: string }) => f.role === 'FinalPdf')
  expect(finalPdf.pageCount).toBeGreaterThan(1)
})
