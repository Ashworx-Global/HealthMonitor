import { useEffect, useRef, useState } from 'react'
import { APP_NAME, BrandMark, Wordmark } from './Brand'

interface TitleBarProps {
  onImport: () => void
  onSettings: () => void
  onGuide: () => void
}

function Icon({ d }: { d: string }) {
  return <svg viewBox="0 0 12 12" width="12" height="12" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="1.3" strokeLinecap="round" strokeLinejoin="round"><path d={d} /></svg>
}

export function TitleBar({ onImport, onSettings, onGuide }: TitleBarProps) {
  const [maximized, setMaximized] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)
  const controls = window.garminWindow

  useEffect(() => {
    if (!controls) return
    let cancelled = false
    void controls.isMaximized().then(value => { if (!cancelled) setMaximized(value) }).catch(() => {})
    const unsubscribe = controls.onMaximized(setMaximized)
    return () => { cancelled = true; unsubscribe() }
  }, [controls])

  useEffect(() => {
    if (!menuOpen) return
    const onKey = (event: KeyboardEvent) => { if (event.key === 'Escape') setMenuOpen(false) }
    const onClick = (event: MouseEvent) => { if (!menuRef.current?.contains(event.target as Node)) setMenuOpen(false) }
    window.addEventListener('keydown', onKey)
    window.addEventListener('mousedown', onClick)
    return () => { window.removeEventListener('keydown', onKey); window.removeEventListener('mousedown', onClick) }
  }, [menuOpen])

  const item = (label: string, action: () => void, danger = false) => (
    <button type="button" role="menuitem" className={danger ? 'menu-item menu-item-danger' : 'menu-item'} onClick={() => { setMenuOpen(false); action() }}>{label}</button>
  )

  return <div className="titlebar">
    <div className="menu-wrap" ref={menuRef}>
      <button type="button" className={menuOpen ? 'tb-btn menu-toggle active' : 'tb-btn menu-toggle'} aria-label="Menu" aria-haspopup="menu" aria-expanded={menuOpen} onClick={() => setMenuOpen(open => !open)}>
        <svg viewBox="0 0 12 12" width="12" height="12" aria-hidden="true" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round"><path d="M2 3.5h8M2 6h8M2 8.5h8" /></svg>
      </button>
      {menuOpen && <div className="menu-dropdown" role="menu" aria-label="Application menu">
        {item('↧  Import watch…', onImport)}
        {item('⚙  Settings…', onSettings)}
        {item('❓  Setup guide', onGuide)}
        <div className="menu-divider" role="separator" />
        {item(`⏻  Quit ${APP_NAME}`, () => { void controls?.quit() }, true)}
      </div>}
    </div>
    <div className="titlebar-drag" onDoubleClick={() => { void controls?.toggleMaximize() }} title="Drag to move · double-click to maximize">
      <BrandMark size={18} className="titlebar-mark" />
      <Wordmark className="titlebar-name" />
      <span className="titlebar-tag">Local-first health archive</span>
    </div>
    <div className="window-controls">
      <button type="button" className="tb-btn" aria-label="Minimize" onClick={() => { void controls?.minimize() }}><Icon d="M2.5 6h7" /></button>
      <button type="button" className="tb-btn" aria-label={maximized ? 'Restore' : 'Maximize'} onClick={() => { void controls?.toggleMaximize() }}><Icon d={maximized ? 'M3.5 3.5h5v5h-5z M1.5 6.5v-5h5' : 'M2.5 2.5h7v7h-7z'} /></button>
      <button type="button" className="tb-btn tb-close" aria-label="Close" onClick={() => { void controls?.close() }}><Icon d="M3 3l6 6M9 3L3 9" /></button>
    </div>
  </div>
}
