import { execFile } from 'node:child_process'

const found = new Map<string, string>()
type Runner = (shell: string, args: string[]) => Promise<string>
const run: Runner = (shell, args) => new Promise((resolve, reject) => {
  execFile(shell, args, { timeout: 5000, maxBuffer: 64 * 1024, env: process.env }, (error, stdout) => error ? reject(error) : resolve(stdout))
})

/**
 * Read an environment variable such as an API key. Apps started from a desktop launcher, an IDE or another
 * tool often miss variables exported in ~/.profile, so on macOS and Linux fall back to asking the user's
 * login shell. Only found values are cached, so setting the variable later works without a restart.
 */
export async function readEnvVar(name: string, env: NodeJS.ProcessEnv = process.env, runner: Runner = run, platform: NodeJS.Platform = process.platform): Promise<string | undefined> {
  if (!/^[A-Z_][A-Z_0-9]*$/.test(name)) return undefined
  if (env[name]) return env[name]
  if (found.has(name)) return found.get(name)
  if (platform === 'win32') return undefined
  const shell = env.SHELL && env.SHELL.startsWith('/') ? env.SHELL : '/bin/sh'
  try {
    // The name is validated above, so it cannot inject shell syntax.
    const value = (await runner(shell, ['-l', '-c', `printf '%s' "\${${name}}"`])).trim()
    if (value) { found.set(name, value); return value }
  } catch { /* shell unavailable or timed out */ }
  return undefined
}
