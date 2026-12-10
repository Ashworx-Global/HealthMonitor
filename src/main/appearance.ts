import { readFile, writeFile } from 'node:fs/promises'
import { join } from 'node:path'
import { isThemeChoice, type ThemeChoice } from '../shared/appearance'

// Kept apart from settings.json so archive settings saves never drop the theme.
const FILE = 'appearance.json'

export async function loadThemeChoice(userData: string): Promise<ThemeChoice> {
  try {
    const parsed = JSON.parse(await readFile(join(userData, FILE), 'utf8')) as { theme?: unknown }
    return isThemeChoice(parsed.theme) ? parsed.theme : 'system'
  } catch {
    return 'system'
  }
}

export async function saveThemeChoice(userData: string, choice: unknown): Promise<ThemeChoice> {
  if (!isThemeChoice(choice)) throw new Error('Unknown theme')
  await writeFile(join(userData, FILE), JSON.stringify({ theme: choice }, null, 2))
  return choice
}
