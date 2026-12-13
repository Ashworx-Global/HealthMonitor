import type { StrengthDetail } from './workout'
import type { NutritionEntry, NutritionLibrary } from './nutrition'
export interface GoogleBackupConfig {
  enabled: boolean
  root?: string
  mode: 'mounted' | 'api'
  /** OAuth 2.0 desktop-app client ID (public, not secret). Only used in api mode. */
  apiClientId?: string
  /** Name of an environment variable holding the OAuth client secret. Never the secret itself. */
  apiSecretRef?: string
}

export interface ArchiveConfig {
  archiveRoot: string
  stagingRoot: string
  timeZone: string
  /** Optional folder of FIT files to import from when no watch is connected (e.g. Garmin Connect exports). */
  sourceFolder?: string
  googleBackup: GoogleBackupConfig
  ai?: { endpoint: string; model: string; keyRef: string }
  /** Path to a locally built companion-app .apk, pushed to a USB-connected phone instead of distributing through Google Play. */
  androidApkPath?: string
  hevy?: HevySettings
  /** Quick-add drink/food presets and repeatable meal combos, pushed to paired phones. */
  nutrition?: NutritionLibrary
}
/** Hevy gym-log import. Only the NAME of the environment variable holding the API key is stored, never the key. */
export interface HevySettings {
  /** Environment variable holding a Hevy Pro API key, e.g. HEVY_API_KEY. */
  keyRef?: string
  /** Folder watched for Hevy CSV exports (Settings → Export data in the Hevy app). */
  csvFolder?: string
}
export interface SourceRef {
  sha256: string; sourcePath: string; originalName: string
  /** Garmin: the watch folder (Activity, Monitor…). Hevy: 'hevy-api' or 'hevy-csv'. */
  kind: string
  /** Which app produced the file. Absent on older Garmin entries, which means 'garmin'. */
  source?: 'garmin' | 'hevy'
}
export const isHevySource = (source: SourceRef): boolean => source.source === 'hevy' || source.kind.startsWith('hevy')
export interface StrengthSet {
  index: number
  /** Hevy set type: normal, warmup, dropset or failure. */
  type: string
  weightKg?: number; reps?: number; distanceMeters?: number; durationSeconds?: number; rpe?: number
}
export interface StrengthExercise { title: string; notes?: string; templateId?: string; supersetId?: number; sets: StrengthSet[] }
/** A gym workout logged in Hevy, normalized from the API or a CSV export. */
export interface StrengthWorkout {
  source: 'hevy'
  /** Hevy workout UUID (API) or a stable hash of title and start time (CSV, which has no IDs). */
  workoutId: string
  origin: 'api' | 'csv'
  title: string; description?: string
  startedAt: string; endedAt: string
  /** Hevy's last-modified time; the CSV export does not include it. */
  updatedAt?: string
  exercises: StrengthExercise[]
  totalSets: number; totalReps: number
  /** Sum of weight × reps over every set that has both, in kilograms. */
  volumeKg: number
  /** SHA-256 of the archived raw payload this was read from. */
  sourceHash: string
}
export interface Coverage { kind: string; state: 'available' | 'unsupported' | 'missing'; reason?: string }
export interface Activity {
  id: string; sport: string; startedAt: string; durationSeconds: number
  distanceMeters?: number; avgHeartRateBpm?: number; maxHeartRateBpm?: number
  calories?: number; ascentMeters?: number; averageSpeedMetersPerSecond?: number
  sourceHash?: string
  /** Number of GPS points in this activity's route file, when it has one. */
  trackPoints?: number
  /** Exercises and sets logged in the phone companion app for this session. */
  strength?: StrengthDetail
  /** 'hevy' for a workout logged only in Hevy; absent for watch-recorded activities. */
  source?: 'garmin' | 'hevy'
  /** Sets and reps from Hevy, attached to the matching watch session or to a Hevy-only activity. */
  workout?: StrengthWorkout
}
export interface HealthMetric {
  kind: string; timestamp: string; value: number; unit: string; sourceHash: string
  /** Garmin monitoring activity type for cumulative counters such as steps. */
  activityType?: string
}
export interface TimestampedObservation { timestamp: string; kind: string; value: number; unit: string }
export interface DayData {
  schemaVersion: 1; day: string; activities: Activity[]; health: HealthMetric[]
  sources: SourceRef[]; coverage: Coverage[]; observations?: TimestampedObservation[]
  /** Food and drink logged on the phone companion app for this day. */
  nutrition?: NutritionEntry[]
}
export type ArchiveState = 'ready' | 'not-created' | 'unreachable'
export interface AiReport { written: number; failures: string[] }
export interface ImportReport {
  imported: number; unchanged: number; pending: number; errors: string[]
  /** Present when AI is configured: commentary written this import, and distinct failure reasons. */
  ai?: AiReport
}
export interface ReprocessReport { days: number; updated: number; files: number; errors: string[] }
export interface HevySyncReport {
  imported: number; updated: number; unchanged: number; deleted: number; pending: number; errors: string[]
  /** What was read: the Hevy API and/or CSV exports. Empty when Hevy is not configured. */
  sources: ('api' | 'csv')[]
  /** CSV files read. */
  files: number
}
export interface InsightOutcome { ok: boolean; reason?: string; summary?: string | null }

/** [latitude, longitude, seconds since activity start, heart rate (bpm) or null, altitude (m) or null] */
export type TrackPoint = [number, number, number, number | null, number | null]
export interface ActivityTrack {
  schemaVersion: 1; activityId: string; sport: string; startedAt: string
  bounds: [[number, number], [number, number]]
  points: TrackPoint[]
}
/** Route files live at data/tracks/<sha256>-<session index>.json inside the day folder. */
export function trackFileName(activityId: string): string {
  if (!/^[a-f0-9]{64}:\d{1,3}$/.test(activityId) && !/^[a-z0-9]{1,64}:\d{1,3}$/.test(activityId)) throw new Error('Invalid activity id')
  return `${activityId.replace(':', '-')}.json`
}

/** A value heuristically pulled from an uploaded medical report. Not watch-verified — always labelled as such in the UI. */
export interface MedicalDataPoint { metric: string; value: number; unit?: string; observedAt?: string }
export type MedicalParseStatus = 'ok' | 'no-text' | 'error'
/** One uploaded medical report, stored at data/medical/<id>/ alongside its original file. */
export interface MedicalReport {
  schemaVersion: 1; id: string; originalName: string; sha256: string; uploadedAt: string
  /** Date the report itself is about, when it could be found in the text (not the upload date). */
  reportDate?: string
  extractedText?: string
  dataPoints: MedicalDataPoint[]
  parse: MedicalParseStatus
  error?: string
}

/** Cached, regenerated-on-demand AI summary for one calendar month (YYYY-MM). */
export interface MonthlySummary {
  schemaVersion: 1; month: string; generatedAt: string
  basedOnDays: string[]; basedOnReports: string[]
  summary: string; suggestions: string[]
  /** True once new data has landed for this month since generation; the next request regenerates. */
  stale: boolean
}
