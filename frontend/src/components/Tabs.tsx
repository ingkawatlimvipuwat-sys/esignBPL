import { useRef, type KeyboardEvent } from 'react'

export interface TabDef<T extends string> { id: T; label: string; count?: number }

/** Accessible tablist: roving tabindex, Left/Right/Home/End. The caller renders the tabpanel with id `${idPrefix}-panel`. */
export function Tabs<T extends string>({ tabs, selected, onSelect, label, idPrefix }: {
  tabs: TabDef<T>[]; selected: T; onSelect: (id: T) => void; label: string; idPrefix: string
}) {
  const refs = useRef<Record<string, HTMLButtonElement | null>>({})
  function onKeyDown(e: KeyboardEvent) {
    const i = tabs.findIndex((t) => t.id === selected)
    let n = -1
    if (e.key === 'ArrowRight') n = (i + 1) % tabs.length
    else if (e.key === 'ArrowLeft') n = (i - 1 + tabs.length) % tabs.length
    else if (e.key === 'Home') n = 0
    else if (e.key === 'End') n = tabs.length - 1
    if (n < 0) return
    e.preventDefault()
    onSelect(tabs[n].id)
    refs.current[tabs[n].id]?.focus()
  }
  return (
    <div role="tablist" aria-label={label} className="tabs" onKeyDown={onKeyDown}>
      {tabs.map((t) => (
        <button key={t.id} ref={(el) => { refs.current[t.id] = el }} type="button" role="tab" id={`${idPrefix}-tab-${t.id}`}
          aria-selected={selected === t.id} aria-controls={`${idPrefix}-panel`} tabIndex={selected === t.id ? 0 : -1}
          className="tab" onClick={() => onSelect(t.id)}>
          <span>{t.label}</span>
          {t.count !== undefined && <span className="count">{t.count}</span>}
        </button>
      ))}
    </div>
  )
}
