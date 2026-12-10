import { describe, expect, test } from 'vitest'
import { explainAdbFailure } from './deploy'

describe('explainAdbFailure', () => {
  test('tells the user to approve the USB debugging prompt', () => {
    expect(explainAdbFailure(new Error('Error: device unauthorized.'))).toMatch(/approve|Allow/)
  })
  test('tells the user no phone is connected', () => {
    expect(explainAdbFailure(new Error('error: no devices/emulators found'))).toMatch(/No phone is connected/)
  })
  test('explains a version/signature mismatch', () => {
    expect(explainAdbFailure(new Error('Failure [INSTALL_FAILED_VERSION_DOWNGRADE]'))).toMatch(/Uninstall the app/)
  })
  test('falls back to the raw adb message otherwise', () => {
    expect(explainAdbFailure(new Error('something odd'))).toContain('something odd')
  })
})
