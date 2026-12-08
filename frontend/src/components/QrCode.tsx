import qrcode from 'qrcode-generator'

/** QR code drawn as inline SVG paths (no innerHTML, no inline styles: CSP D-032). Error correction M. */
export function QrCode({ text, label, size = 160 }: { text: string; label: string; size?: number }) {
  const qr = qrcode(0, 'M')
  qr.addData(text)
  qr.make()
  const n = qr.getModuleCount()
  const quiet = 4
  let d = ''
  for (let r = 0; r < n; r++)
    for (let c = 0; c < n; c++)
      if (qr.isDark(r, c)) d += `M${c + quiet} ${r + quiet}h1v1h-1z`
  const box = n + quiet * 2
  return (
    <svg className="qr" role="img" aria-label={label} width={size} height={size} viewBox={`0 0 ${box} ${box}`} shapeRendering="crispEdges" data-qr-text={text}>
      <rect width={box} height={box} fill="#fff" />
      <path d={d} fill="#000" />
    </svg>
  )
}
