import { expect, it } from 'vitest'
import { readEnvVar } from './env'

it('prefers the process environment and only asks the login shell when the variable is missing', async () => {
  const calls: string[][] = []
  const runner = async (shell: string, args: string[]): Promise<string> => { calls.push([shell, ...args]); return 'from-profile\n' }
  expect(await readEnvVar('DIRECT_KEY', { DIRECT_KEY: 'direct' }, runner, 'linux')).toBe('direct')
  expect(calls).toEqual([])
  expect(await readEnvVar('PROFILE_ONLY_KEY', { SHELL: '/bin/bash' }, runner, 'linux')).toBe('from-profile')
  expect(calls).toEqual([['/bin/bash', '-l', '-c', `printf '%s' "\${PROFILE_ONLY_KEY}"`]])
  expect(await readEnvVar('PROFILE_ONLY_KEY', {}, runner, 'linux')).toBe('from-profile') // cached
  expect(calls).toHaveLength(1)
})
it('does not cache a miss, rejects unsafe names and skips the shell on Windows', async () => {
  let answer = ''
  const runner = async (): Promise<string> => answer
  expect(await readEnvVar('LATER_KEY', {}, runner, 'linux')).toBeUndefined()
  answer = 'now-set'
  expect(await readEnvVar('LATER_KEY', {}, runner, 'linux')).toBe('now-set')
  expect(await readEnvVar('BAD"; rm -rf ~; "', {}, async () => 'x', 'linux')).toBeUndefined()
  expect(await readEnvVar('WIN_KEY', {}, async () => 'x', 'win32')).toBeUndefined()
  expect(await readEnvVar('BROKEN_SHELL_KEY', {}, async () => { throw new Error('timeout') }, 'linux')).toBeUndefined()
})
