import { useState } from 'react'

/** Installs the extension that lets Claude Desktop read daily aggregates and save commentary. */
export function ClaudeDesktopSection() {
  const [state, setState] = useState<{ busy?: boolean; error?: string; result?: { path: string; opened: boolean } }>({})
  const install = async (): Promise<void> => {
    setState({ busy: true })
    try { setState({ result: await window.garmin.installClaudeExtension() }) }
    catch (cause) { setState({ error: String(cause) }) }
  }
  return <div className="settings-divider"><h3>Claude Desktop</h3>
    <p>Ask Claude about your trends and have it save commentary here. No API key or endpoint needed. The daily totals Claude reads are sent to Anthropic; FIT files and GPS routes are not.</p>
    <button type="button" className="secondary-button" disabled={state.busy} onClick={() => { void install() }}>{state.busy ? 'Preparing…' : 'Add to Claude Desktop'}</button>
    {state.result && <small className="hint">{state.result.opened ? 'Confirm the install in Claude Desktop. If it did not open, go to' : 'Claude Desktop did not open. Go to'} Settings → Extensions there and install {state.result.path}</small>}
    {state.error && <small className="hint model-note warn">{state.error}</small>}
  </div>
}
