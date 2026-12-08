import { useId } from 'react'

/** Accessible switch (role=switch). aria-label names it, the visible hint describes it; a 44px target wraps the track. Pass `pending` while saving. */
export function Switch({ checked, onChange, label, disabled, pending, hint }: { checked: boolean; onChange: (v: boolean) => void; label: string; disabled?: boolean; pending?: boolean; hint?: string }) {
  const hintId = useId()
  return (
    <button type="button" role="switch" aria-checked={checked} aria-label={label} aria-describedby={hint ? hintId : undefined} aria-busy={pending || undefined}
      disabled={disabled || pending} className="switch" data-on={checked} onClick={() => onChange(!checked)}>
      <span className="switch-track" aria-hidden="true"><span className="switch-knob" /></span>
      {hint && <span id={hintId} className="switch-hint">{hint}</span>}
    </button>
  )
}
