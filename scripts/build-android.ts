import { existsSync, readdirSync } from 'node:fs'
import { homedir } from 'node:os'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { spawnSync } from 'node:child_process'

/**
 * Builds the Android companion app's debug and release APKs as part of `npm run build`, so they're sitting at
 * their usual Gradle output paths ready to push to a phone — no manual Gradle invocation needed. The release
 * build is signed with the debug key (see android/app/build.gradle.kts) so it installs the same way, without a
 * separate keystore to manage. Skips (without failing the desktop build) when a Java runtime or the Android SDK
 * isn't set up on this machine; a real compile failure once both are found still fails the build.
 */
const root = dirname(dirname(fileURLToPath(import.meta.url)))
const androidDir = join(root, 'android')
const apkPaths = {
  debug: join(androidDir, 'app', 'build', 'outputs', 'apk', 'debug', 'app-debug.apk'),
  release: join(androidDir, 'app', 'build', 'outputs', 'apk', 'release', 'app-release.apk'),
}

const javaBin = process.platform === 'win32' ? 'java.exe' : 'java'
const hasJavaOnPath = (): boolean => { const result = spawnSync('java', ['-version']); return result.error === undefined && result.status !== null }

/** An explicit JAVA_HOME to pass to Gradle; null means "let it find java on PATH itself", which gradlew also supports. */
function findJavaHome(): string | null {
  if (process.env.JAVA_HOME && existsSync(join(process.env.JAVA_HOME, 'bin', javaBin))) return process.env.JAVA_HOME
  const jdksDir = join(homedir(), '.jdks')
  if (!existsSync(jdksDir)) return null
  const candidates = readdirSync(jdksDir).filter(name => /^jdk-(1[7-9]|[2-9][0-9])/.test(name)).sort().reverse()
  return candidates[0] ? join(jdksDir, candidates[0]) : null
}

function findAndroidHome(): string | null {
  const candidate = process.env.ANDROID_HOME ?? process.env.ANDROID_SDK_ROOT ?? join(homedir(), 'Android', 'Sdk')
  return existsSync(candidate) ? candidate : null
}

const javaHome = findJavaHome()
if (javaHome === null && !hasJavaOnPath()) {
  console.log('[build-android] Skipping: no Java runtime found. Set JAVA_HOME to build the companion app APK too.')
  process.exit(0)
}
const androidHome = findAndroidHome()
if (androidHome === null && !existsSync(join(androidDir, 'local.properties'))) {
  console.log('[build-android] Skipping: no Android SDK found. Set ANDROID_HOME (or android/local.properties) to build the companion app APK too.')
  process.exit(0)
}

console.log('[build-android] Building the companion app debug and release APKs…')
const gradlew = process.platform === 'win32' ? 'gradlew.bat' : './gradlew'
const result = spawnSync(gradlew, ['assembleDebug', 'assembleRelease'], {
  cwd: androidDir,
  stdio: 'inherit',
  env: { ...process.env, ...(javaHome ? { JAVA_HOME: javaHome } : {}), ...(androidHome ? { ANDROID_HOME: androidHome } : {}) },
})
if (result.status !== 0) { console.error('[build-android] Build failed.'); process.exit(result.status ?? 1) }
for (const [variant, apkPath] of Object.entries(apkPaths)) {
  console.log(existsSync(apkPath) ? `[build-android] Built ${variant}: ${apkPath}` : `[build-android] Build reported success but ${apkPath} is missing.`)
}
