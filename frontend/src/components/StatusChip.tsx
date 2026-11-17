import { Ban, CircleCheck, CircleX, FilePen, FileSearch, Hourglass, PenLine, Signature, Undo2, type LucideIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { DocumentStatus } from '../api/types'

const MAP: Record<DocumentStatus, { Icon: LucideIcon; strike?: boolean }> = {
  Draft: { Icon: FilePen },
  Registered: { Icon: CircleCheck },
  AwaitingSignatures: { Icon: PenLine },
  AwaitingVerification: { Icon: FileSearch },
  ReturnedForCorrection: { Icon: Undo2 },
  Completed: { Icon: CircleCheck },
  InProgress: { Icon: Signature },
  Finalising: { Icon: Hourglass },
  Rejected: { Icon: CircleX },
  Cancelled: { Icon: Ban, strike: true },
}

/** Status is always icon + text; colour is never the only signal. */
export function StatusChip({ status }: { status: DocumentStatus }) {
  const { t } = useTranslation()
  const m = MAP[status]
  return (
    <span className="chip" data-status={status}>
      <m.Icon aria-hidden="true" size={14} strokeWidth={1.8} />
      <span className={m.strike ? 'strike' : undefined}>{t(`status.${status}`)}</span>
    </span>
  )
}
