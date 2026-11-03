/** Accessible switch (role=switch). The visible text names it; a 44px target wraps the track. */
export function Switch({ checked, onChange, label, disabled, hint }: { checked: boolean; onChange: (v: boolean) => void; label: string; disabled?: boolean; hint?: string }) {
  return (
    <button type="button" role="switch" aria-checked={checked} aria-label={label} disabled={disabled} className="switch" data-on={checked} onClick={() => onChange(!checked)}>
      <span className="switch-track" aria-hidden="true"><span className="switch-knob" /></span>
      {hint && <span className="switch-hint">{hint}</span>}
    </button>
  )
}
