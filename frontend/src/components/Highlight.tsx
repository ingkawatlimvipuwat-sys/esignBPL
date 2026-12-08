const escapeRe = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/** Renders `text` with case-insensitive occurrences of `term` wrapped in <mark>. Built from text nodes only; never injects HTML. */
export function Highlight({ text, term }: { text: string; term?: string }) {
  const needle = term?.trim()
  if (!needle) return <>{text}</>
  const parts: (string | { hit: string })[] = []
  let last = 0
  for (const m of text.matchAll(new RegExp(escapeRe(needle), 'gi'))) {
    if (m.index > last) parts.push(text.slice(last, m.index))
    parts.push({ hit: m[0] })
    last = m.index + m[0].length
  }
  if (last < text.length) parts.push(text.slice(last))
  return <>{parts.map((p, i) => (typeof p === 'string' ? p : <mark key={i}>{p.hit}</mark>))}</>
}
