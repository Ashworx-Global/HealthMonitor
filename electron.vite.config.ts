import { defineConfig } from 'electron-vite'
import { build, type Plugin } from 'vite'

/** Bundle the Claude Desktop extension's server into one self-contained file: it runs outside the app, without node_modules. */
function claudeServer(): Plugin {
  let outDir = 'out/main'
  return {
    name: 'claude-server',
    configResolved(config) { outDir = config.build.outDir },
    async closeBundle() {
      await build({
        configFile: false, logLevel: 'warn', ssr: { noExternal: true },
        build: { ssr: 'src/main/claude/stdio.ts', outDir, emptyOutDir: false, target: 'node20', rollupOptions: { output: { format: 'cjs', entryFileNames: 'claude-server.cjs' } } },
      })
    },
  }
}
export default defineConfig({ main: { plugins: [claudeServer()] }, preload: {}, renderer: {} })
