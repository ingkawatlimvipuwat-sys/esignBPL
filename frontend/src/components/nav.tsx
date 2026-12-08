import { CircleUser, FolderOpen, Inbox, Send, Settings, type LucideIcon } from 'lucide-react'
import type { Me } from '../api/types'

export interface NavItem { to: string; labelKey: string; shortKey?: string; Icon: LucideIcon; end?: boolean; badge?: number }

/** Presentation only: the server enforces every permission. */
export const canSeeAdmin = (me: Me) =>
  me.capabilities.includes('RecordsAdministration') || me.capabilities.includes('AssignRestrictedRoles') || me.adminDepartmentIds.length > 0

export function navItems(me: Me, actionCount?: number): { main: NavItem[]; phone: NavItem[] } {
  const main: NavItem[] = [
    { to: '/', labelKey: 'nav.myActions', Icon: Inbox, end: true, badge: actionCount },
    { to: '/requests', labelKey: 'nav.myRequests', Icon: Send },
    { to: '/register', labelKey: 'nav.register', shortKey: 'nav.registerShort', Icon: FolderOpen, end: true },
  ]
  // Admin settings are desktop/tablet only (UI spec §2): not offered in the phone tab bar.
  const phone = [...main, { to: '/account', labelKey: 'nav.account', Icon: CircleUser } as NavItem]
  if (canSeeAdmin(me)) main.push({ to: '/admin', labelKey: 'nav.admin', Icon: Settings })
  return { main, phone }
}
