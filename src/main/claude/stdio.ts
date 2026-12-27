import { createInterface } from 'node:readline'
import { loadConfig } from '../config'
import { handleLine } from './server'

/**
 * Entry point of the Claude Desktop extension. It is bundled on its own (see electron.vite.config.ts) and run
 * by Claude Desktop's Node runtime, outside Electron. stdout carries the protocol only.
 */
const userData = process.env.HEALTHMONITOR_USER_DATA
if (!userData) { console.error('HEALTHMONITOR_USER_DATA is not set; reinstall the extension from HealthMonitor'); process.exit(1) }

let queue: Promise<void> = Promise.resolve()
createInterface({ input: process.stdin }).on('line', line => {
  if (!line.trim()) return
  // One at a time, so two saves to the same summary cannot interleave.
  queue = queue.then(async () => {
    // Settings are re-read per call, so changing the archive folder needs no reinstall.
    const response = await handleLine(line, process.env.HEALTHMONITOR_VERSION ?? '0.0.0', () => loadConfig(userData))
    if (response) process.stdout.write(`${JSON.stringify(response)}\n`)
  }).catch(error => { console.error(error) })
})
