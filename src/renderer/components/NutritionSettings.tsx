import { useState } from 'react'
import { DEFAULT_PRESETS, GLASS_ML, TIN_ML, type MealTemplate, type MealTemplateItem, type NutritionLibrary, type NutritionPreset } from '../../shared/nutrition'

interface Props {
  value: NutritionLibrary | undefined
  onChange: (next: NutritionLibrary) => void
}

const uid = (): string => Math.random().toString(36).slice(2, 10)
const blankPreset = (): NutritionPreset => ({ id: uid(), name: '', category: 'drink', servings: [{ label: 'Glass', volumeMl: GLASS_ML }, { label: 'Tin', volumeMl: TIN_ML }] })
const blankTemplate = (): MealTemplate => ({ id: uid(), name: '', items: [{ name: '' }] })

/**
 * Settings → Food & drink: quick-add presets (name + a couple of serving sizes, e.g. Glass 250 ml / Tin 330 ml)
 * and repeatable meal combos, both pushed to a paired phone's Food tab on its next sync.
 */
export function NutritionSettings({ value, onChange }: Props) {
  const presets = value?.presets?.length ? value.presets : DEFAULT_PRESETS
  const mealTemplates = value?.mealTemplates ?? []
  const [usingDefaults] = useState(!value?.presets?.length)
  const set = (next: Partial<NutritionLibrary>): void => onChange({ presets, mealTemplates, ...next })

  const updatePreset = (id: string, patch: Partial<NutritionPreset>): void => set({ presets: presets.map(p => p.id === id ? { ...p, ...patch } : p) })
  const updateServing = (presetId: string, i: number, patch: Partial<{ label: string; volumeMl: number }>): void =>
    updatePreset(presetId, { servings: presets.find(p => p.id === presetId)!.servings.map((s, j) => j === i ? { ...s, ...patch } : s) })
  const addServing = (presetId: string): void => updatePreset(presetId, { servings: [...presets.find(p => p.id === presetId)!.servings, { label: 'Serving', volumeMl: GLASS_ML }] })
  const removeServing = (presetId: string, i: number): void => updatePreset(presetId, { servings: presets.find(p => p.id === presetId)!.servings.filter((_, j) => j !== i) })
  const addPreset = (): void => set({ presets: [...presets, blankPreset()] })
  const removePreset = (id: string): void => set({ presets: presets.filter(p => p.id !== id) })

  const updateTemplate = (id: string, patch: Partial<MealTemplate>): void => set({ mealTemplates: mealTemplates.map(t => t.id === id ? { ...t, ...patch } : t) })
  const updateItem = (templateId: string, i: number, patch: Partial<MealTemplateItem>): void =>
    updateTemplate(templateId, { items: mealTemplates.find(t => t.id === templateId)!.items.map((it, j) => j === i ? { ...it, ...patch } : it) })
  const addItem = (templateId: string): void => updateTemplate(templateId, { items: [...mealTemplates.find(t => t.id === templateId)!.items, { name: '' }] })
  const removeItem = (templateId: string, i: number): void => updateTemplate(templateId, { items: mealTemplates.find(t => t.id === templateId)!.items.filter((_, j) => j !== i) })
  const addTemplate = (): void => set({ mealTemplates: [...mealTemplates, blankTemplate()] })
  const removeTemplate = (id: string): void => set({ mealTemplates: mealTemplates.filter(t => t.id !== id) })

  return <div className="settings-divider" aria-label="Food & drink">
    <h3>Food &amp; drink</h3>
    <p className="hint">Quick-add presets and repeatable meal combos for the phone's Food tab. {usingDefaults && 'Starting from the built-in presets below — edit or add to them, then save.'}</p>

    <h4 className="nutrition-subhead">Quick-add presets</h4>
    <div className="nutrition-presets">
      {presets.map(preset => <div className="nutrition-preset-row" key={preset.id}>
        <input className="nutrition-name" value={preset.name} placeholder="Name (e.g. Coke Zero)" onChange={e => updatePreset(preset.id, { name: e.target.value })} />
        <select value={preset.category} onChange={e => updatePreset(preset.id, { category: e.target.value as 'drink' | 'food' })}>
          <option value="drink">Drink</option>
          <option value="food">Food</option>
        </select>
        <div className="nutrition-servings">
          {preset.servings.map((s, i) => <span className="nutrition-serving" key={i}>
            <input className="nutrition-serving-label" value={s.label} placeholder="Glass" onChange={e => updateServing(preset.id, i, { label: e.target.value })} />
            <input className="nutrition-serving-ml" type="number" min={1} max={5000} value={s.volumeMl} onChange={e => updateServing(preset.id, i, { volumeMl: Number(e.target.value) })} />
            <small>ml</small>
            <button type="button" className="icon-button" aria-label="Remove serving" onClick={() => removeServing(preset.id, i)}>×</button>
          </span>)}
          <button type="button" className="secondary-button" onClick={() => addServing(preset.id)}>+ Serving</button>
        </div>
        <button type="button" className="icon-button" aria-label="Remove preset" onClick={() => removePreset(preset.id)}>×</button>
      </div>)}
    </div>
    <button type="button" className="secondary-button" onClick={addPreset}>+ Add preset</button>

    <h4 className="nutrition-subhead">Meal combos</h4>
    <p className="hint">A repeatable combination the phone logs in one tap (e.g. "Breakfast": oats + banana + coffee).</p>
    <div className="nutrition-templates">
      {mealTemplates.map(template => <div className="nutrition-template-row" key={template.id}>
        <input className="nutrition-name" value={template.name} placeholder="Combo name (e.g. Breakfast)" onChange={e => updateTemplate(template.id, { name: e.target.value })} />
        <div className="nutrition-items">
          {template.items.map((item, i) => <span className="nutrition-item" key={i}>
            <input value={item.name} placeholder="Item (e.g. Oats)" onChange={e => updateItem(template.id, i, { name: e.target.value })} />
            <input className="nutrition-serving-ml" type="number" min={0} max={5000} placeholder="ml" value={item.volumeMl ?? ''} onChange={e => updateItem(template.id, i, { volumeMl: e.target.value ? Number(e.target.value) : undefined })} />
            <input className="nutrition-qty" placeholder="qty (e.g. 2 slices)" value={item.quantity ?? ''} onChange={e => updateItem(template.id, i, { quantity: e.target.value || undefined })} />
            <button type="button" className="icon-button" aria-label="Remove item" onClick={() => removeItem(template.id, i)}>×</button>
          </span>)}
          <button type="button" className="secondary-button" onClick={() => addItem(template.id)}>+ Item</button>
        </div>
        <button type="button" className="icon-button" aria-label="Remove combo" onClick={() => removeTemplate(template.id)}>×</button>
      </div>)}
    </div>
    <button type="button" className="secondary-button" onClick={addTemplate}>+ Add meal combo</button>
    <small className="hint">Saved presets and combos reach a paired phone the next time it syncs.</small>
  </div>
}
