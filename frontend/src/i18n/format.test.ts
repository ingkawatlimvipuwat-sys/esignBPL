import { describe, expect, it } from 'vitest'
import { formatDate, formatDateTime } from './format'

describe('date formatting', () => {
  it('uses Buddhist era in Thai', () => {
    expect(formatDate('2026-11-05', 'th')).toBe('5 พ.ย. 2569')
  })
  it('uses day month year in English', () => {
    expect(formatDate('2026-11-05', 'en')).toBe('5 Nov 2026')
  })
  it('renders unknown dates explicitly', () => {
    expect(formatDate(null, 'en')).toBe('Unknown')
    expect(formatDate(null, 'th')).toBe('ไม่ทราบ')
  })
  it('shows server UTC instants in Bangkok time', () => {
    expect(formatDateTime('2026-11-03T07:32:08Z', 'en')).toBe('3 Nov 2026, 14:32 ICT')
    expect(formatDateTime('2026-11-03T07:32:08Z', 'th')).toBe('3 พ.ย. 2569 14:32 น.')
  })
})
