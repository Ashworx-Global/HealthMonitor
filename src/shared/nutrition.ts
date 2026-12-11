/** Food and drink logged on the phone companion app. Kept deliberately low-friction: quick-add presets with a
 * couple of serving sizes, plus repeatable meal combos defined once on the desktop and pushed to the phone. */

export const GLASS_ML = 250
export const TIN_ML = 330

export interface ServingOption { label: string; volumeMl: number }
export interface NutritionPreset { id: string; name: string; category: 'drink' | 'food'; servings: ServingOption[] }
export interface MealTemplateItem { name: string; volumeMl?: number; quantity?: string }
export interface MealTemplate { id: string; name: string; items: MealTemplateItem[] }
/** What the desktop app pushes to a paired phone: quick-add drinks/foods and repeatable meal combos. */
export interface NutritionLibrary { presets: NutritionPreset[]; mealTemplates: MealTemplate[] }

/** One thing eaten or drunk, exactly as sent from the phone and archived. */
export interface NutritionEntry {
  schemaVersion: 1; id: string; name: string; category: 'drink' | 'food'
  loggedAt: string; volumeMl?: number; quantity?: string; notes?: string; device?: string
  /** Preset or meal-template id this came from, if any — informational only. */
  templateId?: string
}

export const DEFAULT_PRESETS: NutritionPreset[] = [
  { id: 'water', name: 'Water', category: 'drink', servings: [{ label: 'Glass', volumeMl: GLASS_ML }, { label: 'Tin', volumeMl: TIN_ML }] },
  { id: 'coffee', name: 'Coffee', category: 'drink', servings: [{ label: 'Cup', volumeMl: GLASS_ML }] },
  { id: 'coke', name: 'Coke', category: 'drink', servings: [{ label: 'Tin', volumeMl: TIN_ML }, { label: 'Glass', volumeMl: GLASS_ML }] },
  { id: 'coke-zero', name: 'Coke Zero', category: 'drink', servings: [{ label: 'Tin', volumeMl: TIN_ML }, { label: 'Glass', volumeMl: GLASS_ML }] },
  { id: 'zip', name: 'Zip', category: 'drink', servings: [{ label: 'Tin', volumeMl: TIN_ML }, { label: 'Glass', volumeMl: GLASS_ML }] },
  { id: 'zip-zero', name: 'Zip Zero', category: 'drink', servings: [{ label: 'Tin', volumeMl: TIN_ML }, { label: 'Glass', volumeMl: GLASS_ML }] },
]

const ID = /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/
const SLUG = /^[a-z0-9][a-z0-9-]{0,39}$/
const CATEGORIES = ['drink', 'food']
const text = (value: unknown, field: string, max: number, required = true): string | undefined => {
  if (value === undefined || value === null || value === '') { if (required) throw new Error(`${field} is required`); return undefined }
  if (typeof value !== 'string') throw new Error(`${field} must be text`)
  const clean = value.replace(/[\u0000-\u001f\u007f]/g, ' ').trim()
  if (required && !clean) throw new Error(`${field} is required`)
  if (clean.length > max) throw new Error(`${field} is longer than ${max} characters`)
  return clean || undefined
}
const instant = (value: unknown, field: string): string => {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,9})?)?(Z|[+-]\d{2}:\d{2})$/.test(value) || Number.isNaN(Date.parse(value))) throw new Error(`${field} must be an ISO date-time with a time zone`)
  return new Date(value).toISOString()
}

/** Strictly check a nutrition entry from the network; throws a readable error for anything malformed. */
export function validateNutritionEntry(input: unknown): NutritionEntry {
  if (!input || typeof input !== 'object') throw new Error('Nutrition entry must be an object')
  const e = input as Record<string, unknown>
  if (e.schemaVersion !== 1) throw new Error('Unsupported nutrition schemaVersion')
  if (typeof e.id !== 'string' || !ID.test(e.id)) throw new Error('Nutrition entry id must be a lowercase UUID')
  if (!CATEGORIES.includes(e.category as string)) throw new Error('category must be "drink" or "food"')
  const loggedAt = instant(e.loggedAt, 'loggedAt')
  if (Date.parse(loggedAt) > Date.now() + 24 * 3600_000) throw new Error('loggedAt is in the future')
  let volumeMl: number | undefined
  if (e.volumeMl !== undefined && e.volumeMl !== null) {
    if (typeof e.volumeMl !== 'number' || !Number.isFinite(e.volumeMl) || e.volumeMl <= 0 || e.volumeMl > 5000) throw new Error('volumeMl must be a number between 0 and 5000')
    volumeMl = Math.round(e.volumeMl)
  }
  return {
    schemaVersion: 1, id: e.id, name: text(e.name, 'name', 80)!, category: e.category as 'drink' | 'food', loggedAt,
    ...(volumeMl !== undefined ? { volumeMl } : {}),
    ...(text(e.quantity, 'quantity', 40, false) ? { quantity: text(e.quantity, 'quantity', 40, false) } : {}),
    ...(text(e.notes, 'notes', 500, false) ? { notes: text(e.notes, 'notes', 500, false) } : {}),
    ...(text(e.device, 'device', 80, false) ? { device: text(e.device, 'device', 80, false) } : {}),
    ...(text(e.templateId, 'templateId', 60, false) ? { templateId: text(e.templateId, 'templateId', 60, false) } : {}),
  }
}

function validateServing(input: unknown, field: string): ServingOption {
  if (!input || typeof input !== 'object') throw new Error(`${field} is malformed`)
  const s = input as Record<string, unknown>
  if (typeof s.volumeMl !== 'number' || !Number.isFinite(s.volumeMl) || s.volumeMl <= 0 || s.volumeMl > 5000) throw new Error(`${field} volumeMl must be a number between 0 and 5000`)
  return { label: text(s.label, `${field} label`, 20)!, volumeMl: Math.round(s.volumeMl) }
}
function validatePreset(input: unknown, i: number): NutritionPreset {
  if (!input || typeof input !== 'object') throw new Error(`Preset ${i + 1} is malformed`)
  const p = input as Record<string, unknown>
  if (!CATEGORIES.includes(p.category as string)) throw new Error(`Preset ${i + 1}: category must be "drink" or "food"`)
  if (!Array.isArray(p.servings) || p.servings.length === 0 || p.servings.length > 6) throw new Error(`Preset ${i + 1}: servings must be a list of 1 to 6`)
  return {
    id: typeof p.id === 'string' && SLUG.test(p.id) ? p.id : text(p.name, `Preset ${i + 1} name`, 40)!.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40) || `preset-${i + 1}`,
    name: text(p.name, `Preset ${i + 1} name`, 40)!,
    category: p.category as 'drink' | 'food',
    servings: p.servings.map((s, j) => validateServing(s, `Preset ${i + 1} serving ${j + 1}`)),
  }
}
function validateMealTemplate(input: unknown, i: number): MealTemplate {
  if (!input || typeof input !== 'object') throw new Error(`Meal template ${i + 1} is malformed`)
  const t = input as Record<string, unknown>
  if (!Array.isArray(t.items) || t.items.length === 0 || t.items.length > 20) throw new Error(`Meal template ${i + 1}: items must be a list of 1 to 20`)
  return {
    id: typeof t.id === 'string' && SLUG.test(t.id) ? t.id : text(t.name, `Meal template ${i + 1} name`, 60)!.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40) || `meal-${i + 1}`,
    name: text(t.name, `Meal template ${i + 1} name`, 60)!,
    items: t.items.map((raw, j): MealTemplateItem => {
      if (!raw || typeof raw !== 'object') throw new Error(`Meal template ${i + 1} item ${j + 1} is malformed`)
      const it = raw as Record<string, unknown>
      let volumeMl: number | undefined
      if (it.volumeMl !== undefined && it.volumeMl !== null) {
        if (typeof it.volumeMl !== 'number' || !Number.isFinite(it.volumeMl) || it.volumeMl <= 0 || it.volumeMl > 5000) throw new Error(`Meal template ${i + 1} item ${j + 1}: volumeMl must be a number between 0 and 5000`)
        volumeMl = Math.round(it.volumeMl)
      }
      return {
        name: text(it.name, `Meal template ${i + 1} item ${j + 1} name`, 80)!,
        ...(volumeMl !== undefined ? { volumeMl } : {}),
        ...(text(it.quantity, 'quantity', 40, false) ? { quantity: text(it.quantity, 'quantity', 40, false) } : {}),
      }
    }),
  }
}
/** Check the presets/meal templates coming from the settings UI before they are saved and pushed to phones. */
export function validateNutritionLibrary(input: unknown): NutritionLibrary {
  if (!input || typeof input !== 'object') throw new Error('Nutrition library must be an object')
  const v = input as Record<string, unknown>
  const presets = Array.isArray(v.presets) ? v.presets : []
  const mealTemplates = Array.isArray(v.mealTemplates) ? v.mealTemplates : []
  if (presets.length > 60) throw new Error('Too many presets (max 60)')
  if (mealTemplates.length > 60) throw new Error('Too many meal templates (max 60)')
  return { presets: presets.map(validatePreset), mealTemplates: mealTemplates.map(validateMealTemplate) }
}

/** "250 ml" / "2 slices" / "1 serving" — whatever amount was logged, or nothing if none was given. */
export function describeAmount(entry: NutritionEntry): string {
  if (entry.volumeMl !== undefined) return `${entry.volumeMl} ml`
  if (entry.quantity) return entry.quantity
  return ''
}
