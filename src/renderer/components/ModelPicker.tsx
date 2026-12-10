import { useCallback, useEffect, useMemo, useState } from 'react'
import type { ModelOption } from '../../main/summary/models'

interface Props { endpoint: string; keyRef: string; value: string; onChange: (model: string) => void }

/** Model field with a searchable list fetched from the provider's /models endpoint. Typing an ID by hand still works. */
export function ModelPicker({ endpoint, keyRef, value, onChange }: Props) {
  const [models, setModels] = useState<ModelOption[] | null>(null)
  const [state, setState] = useState<{ busy: boolean; error?: string }>({ busy: false })
  const [freeOnly, setFreeOnly] = useState(false)

  const load = useCallback(async () => {
    if (!endpoint.trim()) { setState({ busy: false, error: 'Enter the AI endpoint first.' }); return }
    setState({ busy: true })
    try {
      const result = await window.garmin.listModels(endpoint, keyRef)
      if (result.ok) { setModels(result.models); setState({ busy: false }) }
      else { setModels(null); setState({ busy: false, error: result.reason }) }
    } catch (cause) { setState({ busy: false, error: String(cause) }) }
  }, [endpoint, keyRef])

  // Load once when Settings opens with an endpoint already filled in.
  useEffect(() => { if (endpoint.trim() && models === null) void load() }, []) // eslint-disable-line react-hooks/exhaustive-deps

  const shown = useMemo(() => (models ?? []).filter(m => !freeOnly || m.free), [models, freeOnly])
  const selected = models?.find(m => m.id === value.trim())
  const unknown = models !== null && value.trim() !== '' && !selected
  const byName = unknown ? models!.find(m => m.name.toLowerCase() === value.trim().toLowerCase()) : undefined

  return <div className="model-picker">
    <label>AI model {models && <small>({shown.length} available{freeOnly ? ', free only' : ''} — type to search by name or ID)</small>}
      <input list="ai-models" placeholder={models ? 'Search models, e.g. nemotron or free' : 'openai/gpt-4o-mini'} value={value} onChange={e => onChange(e.target.value)} spellCheck={false} />
    </label>
    <datalist id="ai-models">{shown.map(m => <option key={m.id} value={m.id} label={`${m.name}${m.free ? ' · free' : ''}`} />)}</datalist>
    <div className="model-picker-row">
      <button type="button" className="secondary-button" disabled={state.busy} onClick={() => { void load() }}>{state.busy ? 'Loading models…' : models ? '↻ Reload models' : 'Load models from provider'}</button>
      {models && <label className="check-row"><input type="checkbox" checked={freeOnly} onChange={e => setFreeOnly(e.target.checked)} /> Free models only</label>}
    </div>
    {selected && <small className="model-note ok">✓ {selected.name}{selected.free ? ' · free' : ''}{selected.contextLength ? ` · ${Math.round(selected.contextLength / 1000)}k context` : ''}</small>}
    {byName && <small className="model-note warn">That is a display name. <button type="button" className="link-button" onClick={() => onChange(byName.id)}>Use its ID: {byName.id}</button></small>}
    {unknown && !byName && <small className="model-note warn">This provider does not list “{value.trim()}”. Pick a model from the list.</small>}
    {state.error && <small className="model-note warn">{state.error}</small>}
  </div>
}
