export type Lang = 'th' | 'en'
const TZ = 'Asia/Bangkok'

// Some ICU builds add an era label ("พ.ศ.") to Buddhist-calendar output; the UI shows the bare year.
const stripEra = (s: string) => s.replace(/\s?พ\.ศ\.\s?/g, ' ').replace(/\s{2,}/g, ' ').trim()

export function formatDate(iso: string | null | undefined, lang: Lang): string {
  if (!iso) return lang === 'th' ? 'ไม่ทราบ' : 'Unknown'
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  const date = new Date(Date.UTC(y, m - 1, d, 12))
  return lang === 'th'
    ? stripEra(new Intl.DateTimeFormat('th-TH-u-ca-buddhist', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(date))
    : new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(date)
}

export function formatDateTime(iso: string, lang: Lang): string {
  const d = new Date(iso)
  const day = stripEra(new Intl.DateTimeFormat(lang === 'th' ? 'th-TH-u-ca-buddhist' : 'en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: TZ }).format(d))
  const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hour12: false, timeZone: TZ }).format(d)
  return lang === 'th' ? `${day} ${time} น.` : `${day}, ${time} ICT`
}
