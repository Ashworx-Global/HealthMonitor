export const APP_NAME = 'HealthMonitor'

/** The HealthMonitor mark: two stems make an H, the crossbar is one heartbeat. Colours follow the theme. */
export function BrandMark({ size = 32, className }: { size?: number; className?: string }) {
  const small = size <= 20
  return <svg className={className} width={size} height={size} viewBox="0 0 48 48" fill="none" aria-hidden="true">
    <path d="M13 11v26M35 11v26" stroke="var(--hm-text)" strokeWidth={small ? 7 : 6} strokeLinecap="round" />
    <path d="M13 24h6l3.5-8 5 16 3.5-8h4" stroke="var(--hm-vital)" strokeWidth={small ? 5 : 3.5} strokeLinecap="round" strokeLinejoin="round" />
  </svg>
}

export function Wordmark({ className }: { className?: string }) {
  return <span className={className ? `wordmark ${className}` : 'wordmark'}>Health<span className="wordmark-light">Monitor</span></span>
}
