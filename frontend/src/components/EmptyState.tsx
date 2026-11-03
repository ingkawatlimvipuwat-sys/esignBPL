import type { LucideIcon } from 'lucide-react'

export function EmptyState({ icon: Icon, title, body }: { icon: LucideIcon; title: string; body?: string }) {
  return (
    <div className="empty" role="status">
      <Icon aria-hidden="true" size={32} strokeWidth={1.6} />
      <h2>{title}</h2>
      {body && <p style={{ margin: 0 }}>{body}</p>}
    </div>
  )
}
