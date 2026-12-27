import { readFile } from 'node:fs/promises'
import { join } from 'node:path'
import { crc32 } from 'node:zlib'
import { atomicWrite } from '../archive/atomic'
import { TOOLS } from './server'

/** A minimal uncompressed ZIP; an .mcpb extension is a ZIP holding a manifest and the server. */
export function zip(files: { name: string; data: Buffer }[]): Buffer {
  const parts: Buffer[] = [], directory: Buffer[] = []
  let offset = 0
  for (const { name, data } of files) {
    const path = Buffer.from(name, 'utf8')
    // Shared by both header kinds: version, UTF-8 flag, stored, time, date (1980-01-01), CRC, sizes, name length, no extra.
    const common = Buffer.alloc(26)
    common.writeUInt16LE(20, 0); common.writeUInt16LE(0x0800, 2); common.writeUInt16LE(0x21, 8)
    common.writeUInt32LE(crc32(data), 10); common.writeUInt32LE(data.length, 14); common.writeUInt32LE(data.length, 18)
    common.writeUInt16LE(path.length, 22)
    parts.push(Buffer.from('PK\x03\x04', 'latin1'), common, path, data)
    const tail = Buffer.alloc(14)
    tail.writeUInt32LE(offset, 10)
    directory.push(Buffer.from('PK\x01\x02\x14\x00', 'latin1'), common, tail, path)
    offset += 30 + path.length + data.length
  }
  const central = Buffer.concat(directory)
  const end = Buffer.alloc(22)
  end.write('PK\x05\x06', 0, 'latin1')
  end.writeUInt16LE(files.length, 8); end.writeUInt16LE(files.length, 10)
  end.writeUInt32LE(central.length, 12); end.writeUInt32LE(offset, 16)
  return Buffer.concat([...parts, central, end])
}

export function extensionManifest(userData: string, version: string) {
  return {
    manifest_version: '0.3', name: 'healthmonitor', display_name: 'HealthMonitor', version,
    description: 'Lets Claude read your HealthMonitor daily aggregates and save commentary you ask for.',
    long_description: 'Claude sees daily totals and averages only: steps, heart rate, stress, intensity minutes and activity totals. FIT files, GPS routes, device identifiers and API keys are never shared.',
    author: { name: 'HealthMonitor' },
    server: {
      type: 'node', entry_point: 'server/index.cjs',
      mcp_config: { command: 'node', args: ['${__dirname}/server/index.cjs'], env: { HEALTHMONITOR_USER_DATA: userData, HEALTHMONITOR_VERSION: version } },
    },
    tools: TOOLS.map(({ name, description }) => ({ name, description })),
    compatibility: { platforms: ['darwin', 'win32', 'linux'] },
  }
}

/** Build the extension for this computer (it points at this user's settings) and return its path. */
export async function buildClaudeExtension(userData: string, version: string, serverFile = join(__dirname, 'claude-server.cjs')): Promise<string> {
  const path = join(userData, 'HealthMonitor.mcpb')
  await atomicWrite(path, zip([
    { name: 'manifest.json', data: Buffer.from(JSON.stringify(extensionManifest(userData, version), null, 2)) },
    { name: 'server/index.cjs', data: await readFile(serverFile) },
  ]))
  return path
}
