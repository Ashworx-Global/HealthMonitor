import { isThemeChoice, resolveTheme, type ThemeChoice } from '../shared/appearance'

const STORAGE_KEY = 'healthmonitor.theme'
const darkQuery = (): MediaQueryList | null => typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null
let current: ThemeChoice = 'system'
let unwatch: (() => void) | null = null

function paint(): void {
  document.documentElement.dataset.theme = resolveTheme(current, darkQuery()?.matches ?? true)
}

/** Apply a theme to the page. "system" keeps following the OS while the app is open. */
export function applyTheme(choice: ThemeChoice): void {
  current = choice
  unwatch?.(); unwatch = null
  if (choice === 'system') {
    const query = darkQuery()
    if (query) { query.addEventListener('change', paint); unwatch = () => query.removeEventListener('change', paint) }
  }
  paint()
  try { localStorage.setItem(STORAGE_KEY, choice) } catch { /* storage unavailable: still applied for this session */ }
}

export function currentTheme(): ThemeChoice { return current }

/** Paint the last-used theme straight away, then confirm it with the main process. */
export function initTheme(): void {
  let cached: unknown = null
  try { cached = localStorage.getItem(STORAGE_KEY) } catch { /* ignore */ }
  applyTheme(isThemeChoice(cached) ? cached : 'system')
  void window.garmin?.getTheme?.().then(choice => { if (choice !== current) applyTheme(choice) }).catch(() => {})
}

/** Apply now and remember it on disk (also tells the window frame which colour to use). */
export async function chooseTheme(choice: ThemeChoice): Promise<void> {
  applyTheme(choice)
  await window.garmin.setTheme(choice)
}
