/** Appearance choice shared by the main process and the renderer. */
export type ThemeChoice = 'system' | 'dark' | 'light'
export type ResolvedTheme = 'dark' | 'light'

export const THEME_CHOICES: readonly ThemeChoice[] = ['system', 'dark', 'light']

/** Window background per theme, so the frame never flashes the wrong colour before the page paints. */
export const THEME_BACKGROUND: Record<ResolvedTheme, string> = { dark: '#0B1416', light: '#F5F8F7' }

export function isThemeChoice(value: unknown): value is ThemeChoice {
  return typeof value === 'string' && (THEME_CHOICES as readonly string[]).includes(value)
}

export function resolveTheme(choice: ThemeChoice, systemPrefersDark: boolean): ResolvedTheme {
  if (choice === 'system') return systemPrefersDark ? 'dark' : 'light'
  return choice
}
