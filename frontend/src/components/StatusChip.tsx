import { Ban, CircleCheck, FilePen, type LucideIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { DocumentStatus } from '../api/types'

const MAP: Record<DocumentStatus, { Icon: LucideIcon; fg: string; bg: string; strike?: boolean }> = {
  Draft: { Icon: FilePen, fg: 'var(--st-neutral-fg)', bg: 'var(--st-neutral-bg)' },
  Registered: { Icon: CircleCheck, fg: 'var(--st-done-fg)', bg: 'var(--st-done-bg)' },
  Cancelled: { Icon: Ban, fg: 'var(--st-neutral-fg)', bg: 'var(--st-neutral-bg)', strike: true },
}

/** Status is always icon + text; colour is never the only signal. */
export function StatusChip({ status }: { status: DocumentStatus }) {
  const { t } = useTranslation()
  const m = MAP[status]
  return (
    <span className="chip" data-status={status} style={{ color: m.fg, background: m.bg }}>
      <m.Icon aria-hidden="true" size={14} strokeWidth={1.8} />
      <span style={m.strike ? { textDecoration: 'line-through' } : undefined}>{t(`status.${status}`)}</span>
    </span>
  )
}
