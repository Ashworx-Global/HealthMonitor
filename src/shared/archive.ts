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
}
export interface SourceRef { sha256: string; sourcePath: string; originalName: string; kind: string }
export interface Coverage { kind: string; state: 'available' | 'unsupported' | 'missing'; reason?: string }
export interface Activity {
  id: string; sport: string; startedAt: string; durationSeconds: number
  distanceMeters?: number; avgHeartRateBpm?: number; maxHeartRateBpm?: number
  calories?: number; ascentMeters?: number; averageSpeedMetersPerSecond?: number
  sourceHash?: string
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
}
export interface AiReport { written: number; failures: string[] }
export interface ImportReport {
  imported: number; unchanged: number; pending: number; errors: string[]
  /** Present when AI is configured: commentary written this import, and distinct failure reasons. */
  ai?: AiReport
}
export interface InsightOutcome { ok: boolean; reason?: string; summary?: string | null }
