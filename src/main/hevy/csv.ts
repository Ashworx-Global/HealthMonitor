import { createHash } from 'node:crypto'
import type { StrengthExercise, StrengthWorkout } from '../../shared/archive'
import { strengthSet, workoutTotals } from './normalize'

/**
 * Parser for Hevy's CSV workout export (Hevy app → Settings → Export & Import data → Export workouts).
 * One row per set: title, start_time, end_time, description, exercise_title, superset_id, exercise_notes,
 * set_index, set_type, weight_kg (or weight_lbs), reps, distance_km (or distance_miles), duration_seconds, rpe.
 * Times are local wall-clock times without a zone (e.g. "15 Jan 2024, 07:30"), read in the archive's time zone.
 */

/** RFC 4180 CSV: quoted fields, doubled quotes, commas and newlines inside quotes, CRLF, BOM. */
export function parseCsv(text: string): string[][] {
  const rows: string[][] = []
  let row: string[] = [], field = '', quoted = false
  const input = text.replace(/^﻿/, '')
  for (let i = 0; i < input.length; i++) {
    const c = input[i]
    if (quoted) {
      if (c === '"') { if (input[i + 1] === '"') { field += '"'; i++ } else quoted = false }
      else field += c
    } else if (c === '"') quoted = true
    else if (c === ',') { row.push(field); field = '' }
    else if (c === '\n' || c === '\r') {
      if (c === '\r' && input[i + 1] === '\n') i++
      row.push(field); field = ''
      if (row.length > 1 || row[0] !== '') rows.push(row)
      row = []
    } else field += c
  }
  if (quoted) throw new Error('CSV ends inside a quoted field')
  row.push(field)
  if (row.length > 1 || row[0] !== '') rows.push(row)
  return rows
}
const quote = (value: string): string => `"${value.replace(/"/g, '""')}"`
export const toCsvLine = (fields: string[]): string => fields.map(quote).join(',')

const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec']
/** Milliseconds that `timeZone` is ahead of UTC at `ms`. */
function zoneOffset(ms: number, timeZone: string): number {
  const parts = new Intl.DateTimeFormat('en-US', { timeZone, hourCycle: 'h23', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' }).formatToParts(new Date(ms))
  const get = (type: string): number => Number(parts.find(p => p.type === type)!.value)
  return Date.UTC(get('year'), get('month') - 1, get('day'), get('hour'), get('minute'), get('second')) - Math.floor(ms / 1000) * 1000
}
/** Convert a local wall-clock time in `timeZone` to a UTC instant. */
export function localToUtc(year: number, month: number, day: number, hour: number, minute: number, second: number, timeZone: string): Date {
  const wall = Date.UTC(year, month - 1, day, hour, minute, second)
  let guess = wall - zoneOffset(wall, timeZone)
  guess = wall - zoneOffset(guess, timeZone)
  return new Date(guess)
}
/** 12-hour hour + AM/PM to a 24-hour hour. */
function hour24(hour: number, meridiem: string): number {
  const h = hour % 12
  return meridiem.toUpperCase() === 'PM' ? h + 12 : h
}
/**
 * Read Hevy's export time formats: "Nov 17, 2026, 6:19 AM" (the app's current export — month name,
 * day, year, 12-hour clock), "15 Jan 2024, 07:30" (day first, 24-hour — an older or localized export),
 * "2024-01-15 07:30:00", or ISO 8601 with a zone.
 */
export function parseHevyTime(value: string, timeZone: string): Date {
  const text = value.trim()
  if (/^\d{4}-\d{2}-\d{2}T.*(Z|[+-]\d{2}:?\d{2})$/.test(text)) { const d = new Date(text); if (!Number.isNaN(d.valueOf())) return d }
  let m = /^([A-Za-z]{3})[a-z]* (\d{1,2}),? (\d{4}),? (\d{1,2}):(\d{2})(?::(\d{2}))? ?([AaPp][Mm])$/.exec(text)
  if (m && MONTHS.includes(m[1].toLowerCase())) return localToUtc(+m[3], MONTHS.indexOf(m[1].toLowerCase()) + 1, +m[2], hour24(+m[4], m[7]), +m[5], +(m[6] ?? 0), timeZone)
  m = /^(\d{1,2}) ([A-Za-z]{3})[a-z]* (\d{4}),? (\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(text)
  if (m && MONTHS.includes(m[2].toLowerCase())) return localToUtc(+m[3], MONTHS.indexOf(m[2].toLowerCase()) + 1, +m[1], +m[4], +m[5], +(m[6] ?? 0), timeZone)
  m = /^(\d{4})-(\d{2})-(\d{2})[ T](\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(text)
  if (m) return localToUtc(+m[1], +m[2], +m[3], +m[4], +m[5], +(m[6] ?? 0), timeZone)
  throw new Error(`Unrecognised Hevy time "${value}"`)
}

export interface CsvWorkout {
  workout: Omit<StrengthWorkout, 'sourceHash'>
  /** The header and this workout's rows, re-serialized: the raw slice archived for the day. */
  rawCsv: string
}

const LBS_TO_KG = 0.45359237, MILE_TO_M = 1609.344
const numberOf = (value: string | undefined): number | undefined => {
  if (value === undefined || value.trim() === '') return undefined
  const n = Number(value.trim())
  return Number.isFinite(n) ? n : undefined
}

/** Split a Hevy CSV export into workouts. Rows are grouped by title, start and end time. */
export function parseHevyCsv(text: string, timeZone: string): CsvWorkout[] {
  const rows = parseCsv(text)
  if (!rows.length) return []
  const header = rows[0].map(h => h.trim().toLowerCase())
  const col = (name: string): number => header.indexOf(name)
  for (const required of ['title', 'start_time', 'end_time', 'exercise_title']) if (col(required) < 0) throw new Error(`Not a Hevy workout export: column "${required}" is missing`)
  const weightKgCol = col('weight_kg'), weightLbsCol = col('weight_lbs'), distKmCol = col('distance_km'), distMiCol = col('distance_miles'), distMCol = col('distance_meters')
  const get = (row: string[], name: string): string | undefined => { const i = col(name); return i < 0 ? undefined : row[i] }

  const groups = new Map<string, string[][]>()
  for (const row of rows.slice(1)) {
    if (row.every(f => !f.trim())) continue
    const key = [get(row, 'title'), get(row, 'start_time'), get(row, 'end_time')].join('\u0000')
    const list = groups.get(key) ?? []
    list.push(row)
    groups.set(key, list)
  }
  const result: CsvWorkout[] = []
  for (const [key, list] of groups) {
    const first = list[0]
    const title = get(first, 'title')?.trim() || 'Workout'
    const start = parseHevyTime(get(first, 'start_time') ?? '', timeZone)
    const end = parseHevyTime(get(first, 'end_time') ?? '', timeZone)
    const exercises: StrengthExercise[] = []
    for (const row of list) {
      const exerciseTitle = get(row, 'exercise_title')?.trim()
      if (!exerciseTitle) continue
      const setIndex = numberOf(get(row, 'set_index')) ?? 0
      let current = exercises[exercises.length - 1]
      // A new exercise starts when the title changes or the set numbering restarts (same exercise done twice).
      if (!current || current.title !== exerciseTitle || (setIndex === 0 && current.sets.length > 0)) {
        current = { title: exerciseTitle, sets: [] }
        const notes = get(row, 'exercise_notes')?.trim(); if (notes) current.notes = notes
        const superset = numberOf(get(row, 'superset_id')); if (superset !== undefined) current.supersetId = superset
        exercises.push(current)
      }
      const lbs = weightLbsCol >= 0 ? numberOf(row[weightLbsCol]) : undefined
      const miles = distMiCol >= 0 ? numberOf(row[distMiCol]) : undefined
      const km = distKmCol >= 0 ? numberOf(row[distKmCol]) : undefined
      current.sets.push(strengthSet({
        index: setIndex, type: get(row, 'set_type')?.trim(),
        weightKg: weightKgCol >= 0 ? numberOf(row[weightKgCol]) : lbs !== undefined ? Math.round(lbs * LBS_TO_KG * 100) / 100 : undefined,
        reps: numberOf(get(row, 'reps')),
        distanceMeters: distMCol >= 0 ? numberOf(row[distMCol]) : km !== undefined ? km * 1000 : miles !== undefined ? Math.round(miles * MILE_TO_M) : undefined,
        durationSeconds: numberOf(get(row, 'duration_seconds')), rpe: numberOf(get(row, 'rpe')),
      }))
    }
    const workout: Omit<StrengthWorkout, 'sourceHash'> = {
      source: 'hevy', origin: 'csv',
      // The export has no workout IDs, so derive a stable one from what identifies a workout.
      workoutId: `csv-${createHash('sha256').update(key).digest('hex').slice(0, 16)}`,
      title, startedAt: start.toISOString(), endedAt: end.toISOString(), exercises, ...workoutTotals(exercises),
    }
    const description = get(first, 'description')?.trim(); if (description) workout.description = description
    result.push({ workout, rawCsv: [toCsvLine(rows[0]), ...list.map(toCsvLine)].join('\r\n') + '\r\n' })
  }
  return result.sort((a, b) => a.workout.startedAt.localeCompare(b.workout.startedAt))
}
