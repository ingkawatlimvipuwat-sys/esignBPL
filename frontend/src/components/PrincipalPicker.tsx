import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { X } from 'lucide-react'
import { usePrincipals } from '../api/hooks'
import type { Principal, PrincipalKind } from '../api/types'
import { useDebounced } from '../lib/hooks'

/** Search box over GET /principals (min 2 characters, debounced). Shows the chosen principal with a clear button. */
export function PrincipalPicker({ label, kinds, value, onChange }: {
  label: string; kinds?: PrincipalKind[]; value: Principal | null; onChange: (p: Principal | null) => void
}) {
  const { t } = useTranslation()
  const id = useId()
  const [text, setText] = useState('')
  const debounced = useDebounced(text.trim(), 300)
  const query = usePrincipals(debounced)
  const results = (query.data ?? []).filter((p) => !kinds || kinds.includes(p.kind))
  const searching = text.trim().length >= 2

  if (value) {
    return (
      <div className="field">
        <span id={`${id}-l`} className="field-label">{label}</span>
        <div className="picked" aria-labelledby={`${id}-l`} role="group">
          <strong>{value.displayName}</strong>
          <span className="muted">{t(`principal.${value.kind}`)}</span>
          <button type="button" className="btn btn-secondary picked-x" onClick={() => { onChange(null); setText('') }} aria-label={t('picker.clear', { name: value.displayName })}>
            <X aria-hidden="true" size={16} />
          </button>
        </div>
      </div>
    )
  }
  return (
    <div className="field picker">
      <label htmlFor={`${id}-q`}>{label}</label>
      {/* Enter must not submit a surrounding form (the picker is used inside the confirm panel). */}
      <input id={`${id}-q`} type="search" autoComplete="off" value={text} onChange={(e) => setText(e.target.value)}
        onKeyDown={(e) => { if (e.key === 'Enter') e.preventDefault() }}
        aria-describedby={`${id}-h`} />
      <span id={`${id}-h`} className="muted">{t('picker.hint')}</span>
      <div aria-live="polite">
        {searching && debounced === text.trim() && query.isSuccess && results.length === 0 && <p className="muted">{t('picker.none')}</p>}
        {query.isError && <p className="field-error">{t('picker.failed')}</p>}
      </div>
      {results.length > 0 && (
        <ul className="picker-list" aria-label={t('picker.results')}>
          {results.map((p) => (
            <li key={`${p.kind}:${p.id}`}>
              <button type="button" onClick={() => onChange(p)}>
                <span>{p.displayName}</span><span className="muted">{t(`principal.${p.kind}`)}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
