import { expect, it } from 'vitest'
import { renderToStaticMarkup } from 'react-dom/server'
import { Dashboard } from './App'
import type { DayData, StrengthWorkout } from '../shared/archive'
const day: DayData = { schemaVersion: 1, day: '2026-11-07', activities: [], health: [], coverage: [{ kind: 'sleep_duration', state: 'unsupported' }], observations: [{ timestamp: '2026-11-07T06:00:00Z', kind: 'sleep_level:awake', value: 1, unit: 'event' }], sources: [{ sha256: 'abc', originalName: 'ride.fit', kind: 'Activity', sourcePath: 'GARMIN/Activity/ride.fit' }] }
it('shows archive unavailable without pretending local staged files are loaded', () => {
  const html = renderToStaticMarkup(<Dashboard days={[]} selected={null} summary={null} status={{ archiveRoot: 'G:\\My Drive\\GarminData', archiveAvailable: false, watchRoot: null, lastImport: null, cloudSyncConfirmed: false }} error="Drive archive unavailable" onSelect={() => {}} onImport={() => {}} onSettings={() => {}} />)
  expect(html).toContain('Archive location unreachable')
  expect(html).toContain('Open settings')
  expect(html).not.toContain('Synced to Google')
  expect(html).not.toContain('Saved to mounted Drive')
})
it('shows day source and Markdown alongside unverified cloud-sync status', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary="# My ride" status={{ archiveRoot: 'G:\\My Drive\\GarminData', archiveAvailable: true, watchRoot: 'E:\\', lastImport: { imported: 1, unchanged: 0, pending: 0, errors: [] }, cloudSyncConfirmed: false }} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('My ride')
  const details = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary="# My ride" status={null} error={null} onSelect={() => {}} onImport={() => {}} initialTab="details" />)
  expect(details).toContain('ride.fit')
  expect(details).toContain('sleep-level event')
  expect(html).toContain('Archive folder ready')
  expect(html).toContain('Settings')
})
it('shows AI failure reasons from the last import and an on-demand insights button', () => {
  const lastImport = { imported: 1, unchanged: 0, pending: 0, errors: [], ai: { written: 0, failures: ['Environment variable OPENROUTER_API_KEY is not set for GarminData.'] } }
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary={null} status={{ archiveRoot: '/archive', archiveAvailable: true, watchRoot: null, lastImport, cloudSyncConfirmed: false }} error={null} onSelect={() => {}} onImport={() => {}} onSettings={() => {}} insight={{ busy: false, ok: false, message: 'AI service returned HTTP 401.' }} onGenerateInsights={() => {}} initialTab="map" />)
  expect(html).toContain('AI commentary failed:')
  expect(html).toContain('OPENROUTER_API_KEY is not set')
  expect(html).toContain('Generate AI insights')
  expect(html).toContain('AI service returned HTTP 401.')
})
it('shows a grouped exercise summary in the map tab for a Hevy gym day with no GPS route', () => {
  const workout: StrengthWorkout = {
    source: 'hevy', workoutId: 'w1', origin: 'api', title: 'Push Day',
    startedAt: '2026-11-07T07:00:00Z', endedAt: '2026-11-07T08:00:00Z',
    exercises: [{ title: 'Bench Press', sets: [{ index: 0, type: 'normal', weightKg: 60, reps: 10 }] }],
    totalSets: 1, totalReps: 10, volumeKg: 600, sourceHash: 'hevy-hash',
  }
  const gymDay: DayData = { ...day, activities: [{ id: 'hevy-w1', sport: 'strength', startedAt: workout.startedAt, durationSeconds: 3600, source: 'hevy', sourceHash: 'hevy-hash', workout }] }
  const html = renderToStaticMarkup(<Dashboard days={[gymDay]} selected={gymDay} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} initialTab="map" />)
  expect(html).toContain('Today')
  expect(html).toContain('lifting')
  expect(html).toContain('Bench Press')
  expect(html).toContain('600')
  expect(html).not.toContain('No GPS route')
})
it('treats a not-yet-created archive as onboarding, not an error', () => {
  const status = { archiveRoot: '/home/user/GarminData', archiveAvailable: false, archiveState: 'not-created' as const, watchRoot: null, lastImport: null, cloudSyncConfirmed: false as const }
  const html = renderToStaticMarkup(<Dashboard days={[]} selected={null} summary={null} status={status} error={null} onSelect={() => {}} onImport={() => {}} onSettings={() => {}} onGuide={() => {}} />)
  expect(html).toContain('No archive yet.')
  expect(html).toContain('/home/user/GarminData')
  expect(html).toContain('FIT source folder')
  expect(html).not.toContain('role="alert"')
  expect(html).not.toContain('Drive archive unavailable')
})
it('offers re-processing for a ready archive and reports its result and unreadable days', () => {
  const status = { archiveRoot: '/archive', archiveAvailable: true, archiveState: 'ready' as const, watchRoot: null, lastImport: null, cloudSyncConfirmed: false as const }
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary={null} status={status} error={null} onSelect={() => {}} onImport={() => {}} onReprocess={() => {}} reprocess={{ busy: false, report: { days: 98, updated: 40, files: 117, errors: [] } }} archiveErrors={['2026-03-01: Unexpected token']} />)
  expect(html).toContain('Re-process archive')
  expect(html).toContain('Re-processed 117 archived FIT files across 98 days · 40 days gained new data.')
  expect(html).toContain('1 archived day could not be read and is hidden: 2026-03-01')
})
it('renders the day summary as Markdown without running embedded HTML or links', () => {
  const md = '<!-- garmin-data:start -->\n# 2026-11-10\n\n## Health and coverage\n- Steps: **3,219**\n\n<img src=x onerror=alert(1)>\n\nSee [click](https://evil.example) and ![pic](https://tracker.example/p.png)\n<!-- garmin-data:end -->\n'
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary={md} status={{ archiveRoot: '/a', archiveAvailable: true, watchRoot: null, lastImport: null, cloudSyncConfirmed: false }} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('<h1>2026-11-10</h1>')
  expect(html).toContain('<h2>Health and coverage</h2>')
  expect(html).toContain('<li>Steps: <strong>3,219</strong></li>')
  expect(html).not.toContain('garmin-data:start')
  expect(html).not.toContain('onerror')
  expect(html).not.toContain('<a ')
  expect(html).toContain('class="md-link"')
  expect(html).not.toContain('tracker.example/p.png"')
  expect(html).toContain('[image: pic]')
})
it('renders the model picker as a searchable field that still accepts a typed ID', async () => {
  const { ModelPicker } = await import('./components/ModelPicker')
  const html = renderToStaticMarkup(<ModelPicker endpoint="https://openrouter.ai/api/v1/chat/completions" keyRef="OPENROUTER_API" value="openai/gpt-4o-mini" onChange={() => {}} />)
  expect(html).toContain('list="ai-models"')
  expect(html).toContain('value="openai/gpt-4o-mini"')
  expect(html).toContain('Load models from provider')
})
it('marks activities with GPS routes and shows the route map for the day', () => {
  const ride: DayData = { ...day, activities: [
    { id: 'abc:0', sport: 'cycling', startedAt: '2026-11-07T06:15:29Z', durationSeconds: 3600, distanceMeters: 20000, trackPoints: 900 },
    { id: 'abc:1', sport: 'training', startedAt: '2026-11-07T18:00:00Z', durationSeconds: 1800 },
  ] }
  const status = { archiveRoot: '/a', archiveAvailable: true, watchRoot: null, lastImport: null, cloudSyncConfirmed: false as const }
  const details = renderToStaticMarkup(<Dashboard days={[ride]} selected={ride} summary={null} status={status} error={null} onSelect={() => {}} onImport={() => {}} initialTab="details" />)
  expect(details.match(/⌖ route/g)).toHaveLength(1)
  const map = renderToStaticMarkup(<Dashboard days={[ride]} selected={ride} summary={'<!-- garmin-data:start -->\n# x\n\n## AI commentary (not medical advice)\nA calm and steady ride.\n<!-- garmin-data:end -->'} status={status} error={null} onSelect={() => {}} onImport={() => {}} initialTab="map" />)
  expect(map).toContain('Background map')
  expect(map).toContain('Colour by heart rate')
  expect(map).toContain('ROUTE')
  expect(map).toContain('AI INSIGHTS')
  expect(map).toContain('A calm and steady ride.')

})

it('lays out tabs at the top of the journal and trends with stress below it', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary="# Hello" status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('role="tablist"')
  expect(html).toMatch(/aria-selected="true"[^>]*>Summary/)
  expect(html).toContain('Activities &amp; data')
  expect(html).toContain('Map &amp; AI insights')
  expect(html.indexOf('Daily journal')).toBeLessThan(html.indexOf('Stress readings'))
  expect(html.indexOf('Stress readings')).toBeGreaterThan(html.indexOf('>Trends<'))
})
it('names the clicked day in the empty state instead of acting as if nothing was picked', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={null} selectedDay="2026-11-15" summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('Sunday, 15 November 2026')
  expect(html).toContain('No data recorded for this day.')
  expect(html).not.toContain('Select a day in the calendar')
})
it('falls back to the generic prompt before any day has been picked', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={null} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('Select a day in the calendar')
  expect(html).toContain('Pick a day in the calendar to see its readings.')
})
it('shows a calendar with sport icons on activity days, dots on health-only days, and every day clickable even with no data', async () => {
  const { CalendarNav } = await import('./components/CalendarNav')
  const days: DayData[] = [
    { ...day, day: '2026-12-09', activities: [{ id: 'a:0', sport: 'cycling', startedAt: '2026-12-09T05:41:00Z', durationSeconds: 3700 }] },
    { ...day, day: '2026-12-03', activities: [{ id: 'b:0', sport: 'swimming', startedAt: '2026-12-03T05:00:00Z', durationSeconds: 1800 }, { id: 'c:0', sport: 'training', startedAt: '2026-12-03T17:00:00Z', durationSeconds: 1800 }] },
    { ...day, day: '2026-12-01', activities: [] },
  ]
  const html = renderToStaticMarkup(<CalendarNav days={days} selected="2026-12-09" onSelect={() => {}} />)
  expect(html).toMatch(/December 2026/)
  expect(html).toContain('title="2026-12-09: cycling"')
  expect(html).toContain('sport-cycling')
  expect(html).toContain('title="2026-12-03: swimming, training"')
  expect(html).toContain('class="calendar-more">2<')
  expect(html).toContain('title="2026-12-01: health data"')
  expect(html).toMatch(/class="calendar-day has-data has-activity selected"/)
  // December 2026 has 31 days; every one of them is a clickable button, data or not.
  expect(html.match(/<button[^>]*calendar-day/g)).toHaveLength(31)
  expect(html).toContain('title="2026-12-02: no data"')
  expect(html).toMatch(/class="calendar-day empty"/)
  expect(html).toContain('aria-label="Next month" disabled')
})
it('lists the exercises and sets logged on the phone for a strength session', () => {
  const gym: DayData = { ...day, day: '2026-12-08', activities: [{ id: 'workout-3f2b8c1e-4d5a-4b6c-8d7e-9f0a1b2c3d4e', sport: 'strength', startedAt: '2026-12-08T14:05:00Z', durationSeconds: 3420, strength: { workoutId: '3f2b8c1e-4d5a-4b6c-8d7e-9f0a1b2c3d4e', name: 'Push day', totalSets: 3, totalReps: 22, totalVolumeKg: 900, exercises: [{ name: 'Bench Press (Barbell)', sets: [{ kind: 'warmup', weightKg: 40, reps: 10 }, { kind: 'normal', weightKg: 60, reps: 8 }] }] } }] }
  const html = renderToStaticMarkup(<Dashboard days={[gym]} selected={gym} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} initialTab="details" />)
  expect(html).toContain('Push day · 1 exercises · 3 working sets · 900 kg volume')
  expect(html).toContain('Bench Press (Barbell)</strong> 40 kg × 10 (warm-up), 60 kg × 8')
})
it('shows the HealthMonitor name and mark instead of the old GarminData branding', () => {
  const html = renderToStaticMarkup(<Dashboard days={[]} selected={null} summary={null} status={{ archiveRoot: '/a', archiveAvailable: false, archiveState: 'not-created', watchRoot: null, lastImport: null, cloudSyncConfirmed: false }} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('Health<span class="wordmark-light">Monitor</span>')
  expect(html).toContain('HealthMonitor will create')
  expect(html).toContain('HealthMonitor · Local-first archive')
  expect(html).not.toContain('GarminData will create')
  expect(html).not.toContain('◈')
})
it('offers System, Dark and Light themes in settings with the current one selected', async () => {
  const { ThemeSwitcher } = await import('./components/ThemeSwitcher')
  const html = renderToStaticMarkup(<ThemeSwitcher initial="light" />)
  expect(html).toContain('Appearance')
  expect(html.match(/type="radio"/g)).toHaveLength(3)
  expect(html).toContain('checked="" value="light"')
  expect(html).toContain('System')
  expect(html).toContain('Dark')
})

it('makes the archive totals cards real buttons that open a list', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  for (const label of ['ARCHIVED DAYS', 'TOTAL ACTIVITIES', 'DISTANCE RECORDED', 'MOST RECENT']) expect(html).toMatch(new RegExp(`<button[^>]*metric-card[^>]*><span>${label}</span>`))
  expect(html).toContain('aria-expanded="false"')
  expect(html).toContain('open this day')
})
it('shows the health timeline and sleep widgets above the trends, and nothing for an empty archive', () => {
  const html = renderToStaticMarkup(<Dashboard days={[day]} selected={day} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(html).toContain('Health timeline')
  expect(html).toContain('Sleep &amp; overnight recovery')
  expect(html.indexOf('Health timeline')).toBeLessThan(html.indexOf('>Trends<'))
  expect(html).toContain('Sleep length and stages are not in your watch')
  const empty = renderToStaticMarkup(<Dashboard days={[]} selected={null} summary={null} status={null} error={null} onSelect={() => {}} onImport={() => {}} />)
  expect(empty).not.toContain('Health timeline')
  expect(empty).not.toContain('overnight recovery')
})
