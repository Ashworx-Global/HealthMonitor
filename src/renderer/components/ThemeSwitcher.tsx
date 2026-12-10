import { useState } from 'react'
import type { ThemeChoice } from '../../shared/appearance'
import { chooseTheme, currentTheme } from '../theme'

const OPTIONS: { value: ThemeChoice; label: string; hint: string }[] = [
  { value: 'system', label: 'System', hint: 'Match your computer' },
  { value: 'dark', label: 'Dark', hint: 'Easy on the eyes' },
  { value: 'light', label: 'Light', hint: 'Reports and daylight' },
]

/** Appearance picker for the Settings dialog. Applies and saves straight away. */
export function ThemeSwitcher({ initial, onError }: { initial?: ThemeChoice; onError?: (message: string) => void }) {
  const [selected, setSelected] = useState<ThemeChoice>(initial ?? currentTheme())
  const pick = (choice: ThemeChoice) => {
    setSelected(choice)
    void chooseTheme(choice).catch(cause => onError?.(`Could not save the theme: ${String(cause)}`))
  }
  return <fieldset className="theme-switcher">
    <legend>Appearance</legend>
    <div className="theme-options" role="radiogroup" aria-label="Theme">
      {OPTIONS.map(option => <label key={option.value} className={selected === option.value ? 'theme-option selected' : 'theme-option'}>
        <input type="radio" name="hm-theme" value={option.value} checked={selected === option.value} onChange={() => pick(option.value)} />
        <span className={`theme-preview theme-preview-${option.value}`} aria-hidden="true"><span /><span /></span>
        <span className="theme-option-label">{option.label}</span>
        <small>{option.hint}</small>
      </label>)}
    </div>
    <small className="theme-note">Changes apply immediately. The light theme is also the best choice for printing reports for your doctor.</small>
  </fieldset>
}
