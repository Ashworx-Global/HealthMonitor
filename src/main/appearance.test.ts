import { afterEach, expect, it } from 'vitest'
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { loadThemeChoice, saveThemeChoice } from './appearance'
import { resolveTheme } from '../shared/appearance'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
const temp = async () => { const dir = await mkdtemp(join(tmpdir(), 'hm-appearance-')); dirs.push(dir); return dir }

it('follows the system theme until the user picks one', async () => {
  expect(await loadThemeChoice(await temp())).toBe('system')
})

it('saves and reloads a theme choice without touching settings.json', async () => {
  const dir = await temp()
  await writeFile(join(dir, 'settings.json'), '{"archiveRoot":"/a"}')
  await saveThemeChoice(dir, 'light')
  expect(await loadThemeChoice(dir)).toBe('light')
  expect(await readFile(join(dir, 'settings.json'), 'utf8')).toBe('{"archiveRoot":"/a"}')
})

it('rejects unknown themes and ignores a corrupt file', async () => {
  const dir = await temp()
  await expect(saveThemeChoice(dir, 'neon')).rejects.toThrow('Unknown theme')
  await writeFile(join(dir, 'appearance.json'), '{not json')
  expect(await loadThemeChoice(dir)).toBe('system')
})

it('resolves system to the OS preference', () => {
  expect(resolveTheme('system', true)).toBe('dark')
  expect(resolveTheme('system', false)).toBe('light')
  expect(resolveTheme('light', true)).toBe('light')
  expect(resolveTheme('dark', false)).toBe('dark')
})
