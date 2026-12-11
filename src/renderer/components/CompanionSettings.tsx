import { useCallback, useEffect, useState } from 'react'
import type { CompanionStatus } from '../../main/companion/server'
import type { AdbStatus } from '../../main/companion/deploy'

const when = (iso?: string): string => iso ? new Date(iso).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : 'never'

/** The build Settings is currently pointed at, if any — shown next to both the USB and wireless push buttons so it's clear what's about to go out. */
function useApkInfo(apkPath: string | undefined, onError: (message: string) => void) {
  const [info, setInfo] = useState<{ path: string | null; exists: boolean; versionCode?: number; versionName?: string } | null>(null)
  useEffect(() => { void window.garmin.companionApkInfo().then(setInfo).catch(cause => onError(String(cause))) }, [apkPath, onError])
  return info
}

/** Push a locally built APK to a USB-connected phone with adb, instead of distributing through Google Play. */
function UsbUpdate({ apkPath, onError }: { apkPath?: string; onError: (message: string) => void }) {
  const [adb, setAdb] = useState<AdbStatus | null>(null)
  const [checking, setChecking] = useState(false)
  const [pushing, setPushing] = useState(false)
  const [result, setResult] = useState<string | null>(null)
  const apk = useApkInfo(apkPath, onError)
  const refresh = useCallback(() => {
    setChecking(true)
    return window.garmin.companionAdbStatus().then(setAdb).catch(cause => onError(String(cause))).finally(() => setChecking(false))
  }, [onError])
  useEffect(() => { void refresh() }, [refresh])
  const ready = adb?.devices.filter(d => d.state === 'device') ?? []
  const push = () => {
    setPushing(true); setResult(null)
    void window.garmin.companionPushApk()
      .then(device => setResult(`Installed on ${device.model ?? device.serial}.`))
      .catch(cause => setResult(String(cause)))
      .finally(() => setPushing(false))
  }
  return <div className="settings-divider">
    <h3>USB app updates</h3>
    <p>Push the companion app straight to a phone connected by USB — no Google Play listing needed.</p>
    <div className="usb-update-row">
      <button type="button" className="secondary-button" disabled={checking} onClick={() => void refresh()}>{checking ? <><span className="spinner" aria-hidden="true"/> Checking…</> : 'Check phone'}</button>
      <small className="hint">
        {!adb ? 'Checking…' : !adb.adbPath ? 'adb was not found. Install Android platform-tools or set ANDROID_HOME.'
          : ready.length === 1 ? `Connected: ${ready[0].model ?? ready[0].serial}`
          : ready.length > 1 ? 'More than one phone connected — disconnect all but one.'
          : adb.devices.some(d => d.state === 'unauthorized') ? 'Phone connected but not authorized — unlock it and tap "Allow" on the USB debugging prompt.'
          : 'No phone connected via USB.'}
      </small>
    </div>
    <button type="button" className="secondary-button" disabled={!apkPath || ready.length !== 1 || pushing} onClick={push}>{pushing ? <><span className="spinner" aria-hidden="true"/> Updating phone…</> : 'Push update via USB'}</button>
    {!apkPath && <small className="hint">Set the Android APK path above first.</small>}
    {apkPath && apk && !apk.exists && <small className="hint">No APK file at that path — run `npm run build` first.</small>}
    {apkPath && apk?.exists && <small className="hint">Will install {apk.versionName ? `v${apk.versionName}` : 'build'}{apk.versionCode ? ` (${apk.versionCode})` : ''}.</small>}
    {result && <div className="import-status">{result}</div>}
  </div>
}

/** Push the configured APK to every paired phone over Wi-Fi: they fetch and install it next time they check in, no USB needed. */
function WirelessUpdate({ apkPath, pushedUpdate, pairedCount, onError, onPushed }: { apkPath?: string; pushedUpdate: CompanionStatus['pushedUpdate']; pairedCount: number; onError: (message: string) => void; onPushed: (status: CompanionStatus) => void }) {
  const [busy, setBusy] = useState(false)
  const apk = useApkInfo(apkPath, onError)
  const push = () => {
    setBusy(true)
    void window.garmin.companionPushUpdate().then(onPushed).catch(cause => onError(String(cause))).finally(() => setBusy(false))
  }
  const clear = () => {
    setBusy(true)
    void window.garmin.companionClearPushedUpdate().then(onPushed).catch(cause => onError(String(cause))).finally(() => setBusy(false))
  }
  return <div className="settings-divider">
    <h3>Wireless app updates</h3>
    <p>Push the companion app to every paired phone over Wi-Fi — each phone fetches and installs it the next time it syncs, no cable needed.</p>
    <button type="button" className="secondary-button" disabled={!apkPath || busy || pairedCount === 0} onClick={push}>{busy ? 'Working…' : '📲 Push update to paired phones'}</button>
    {!apkPath && <small className="hint">Set the Android APK path above first.</small>}
    {apkPath && apk && !apk.exists && <small className="hint">No APK file at that path — run `npm run build` first.</small>}
    {apkPath && apk?.exists && <small className="hint">Will push {apk.versionName ? `v${apk.versionName}` : 'build'}{apk.versionCode ? ` (${apk.versionCode})` : ''}.</small>}
    {apkPath && pairedCount === 0 && <small className="hint">Pair a phone first.</small>}
    {pushedUpdate && <div className="import-status">Pushed {pushedUpdate.versionName ? `v${pushedUpdate.versionName} ` : ''}{new Date(pushedUpdate.pushedAt).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })} · {(pushedUpdate.size / 1024 / 1024).toFixed(1)} MB · sha256 {pushedUpdate.sha256.slice(0, 10)}…<button type="button" className="error-action" disabled={busy} onClick={clear}>Stop offering it</button></div>}
  </div>
}

/** Settings section for the Android companion: turn the receiver on, pair a phone with a one-time code, remove phones. */
export function CompanionSettings({ onError, apkPath }: { onError: (message: string) => void; apkPath?: string }) {
  const [status, setStatus] = useState<CompanionStatus | null>(null)
  const [now, setNow] = useState(Date.now())
  const refresh = useCallback(() => window.garmin.companionStatus().then(setStatus).catch(cause => onError(String(cause))), [onError])
  useEffect(() => { void refresh() }, [refresh])
  // Poll quickly while a code is showing so the new phone appears as soon as it pairs.
  useEffect(() => {
    const timer = setInterval(() => { setNow(Date.now()); if (status?.pairing) void refresh() }, status?.pairing ? 1500 : 10000)
    return () => clearInterval(timer)
  }, [status?.pairing, refresh])
  const act = (call: Promise<CompanionStatus>): void => { void call.then(setStatus).catch(cause => onError(String(cause))) }
  if (!status) return <div className="settings-divider"><h3>Phone companion</h3><p>Loading…</p></div>
  const left = status.pairing ? Math.max(0, Math.round((Date.parse(status.pairing.expiresAt) - now) / 1000)) : 0
  return <div className="settings-divider companion-settings">
    <h3>Phone companion</h3>
    <p>Log gym sessions in the Health Monitor app on your Android phone; finished workouts are sent here and archived with your watch data.</p>
    <label className="check-row"><input type="checkbox" checked={status.enabled} onChange={e => act(window.garmin.companionSetEnabled(e.target.checked))} /> Let paired phones send workouts to this computer</label>
    {status.enabled && (status.running
      ? <small className="hint">Listening on {status.addresses.length ? status.addresses.map(a => `${a}:${status.port}`).join(', ') : `port ${status.port}`} · over USB the phone uses 127.0.0.1:{status.port}. Only phones you pair can send data.</small>
      : <div className="ai-status failed" role="status">{status.error ?? 'The phone receiver is not running.'}</div>)}
    {status.pairing && left > 0 ? <div className="pairing-code" role="status">
      <span>Enter this code in the phone app</span>
      <strong aria-label={`Pairing code ${status.pairing.code.split('').join(' ')}`}>{status.pairing.code.slice(0, 3)} {status.pairing.code.slice(3)}</strong>
      <small>{status.name} · expires in {Math.floor(left / 60)}:{String(left % 60).padStart(2, '0')}</small>
      <button type="button" className="secondary-button" onClick={() => act(window.garmin.companionCancelPairing())}>Cancel</button>
    </div> : <button type="button" className="secondary-button" onClick={() => act(window.garmin.companionStartPairing())}>📱 Pair a phone</button>}
    {status.devices.length > 0 && <div className="paired-devices">
      {status.devices.map(d => <div className="source-entry" key={d.id}>{d.name}<small>Paired {when(d.pairedAt)} · last sync {when(d.lastSeen)} · {d.workouts} {d.workouts === 1 ? 'workout' : 'workouts'}</small>
        <button type="button" className="error-action" onClick={() => act(window.garmin.companionRemoveDevice(d.id))}>Remove</button></div>)}
    </div>}
    <WirelessUpdate apkPath={apkPath} pushedUpdate={status.pushedUpdate} pairedCount={status.devices.length} onError={onError} onPushed={setStatus} />
    <UsbUpdate apkPath={apkPath} onError={onError} />
  </div>
}
