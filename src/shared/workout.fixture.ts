/** A realistic workout as the phone app sends it, for tests. */
export const sampleWorkout = (over: Record<string, unknown> = {}) => ({
  schemaVersion: 1, id: '3f2b8c1e-4d5a-4b6c-8d7e-9f0a1b2c3d4e', name: 'Push day',
  startedAt: '2026-12-08T16:05:00+02:00', endedAt: '2026-12-08T17:02:00+02:00',
  exercises: [
    { name: 'Bench Press (Barbell)', muscle: 'Chest', sets: [{ kind: 'warmup', weightKg: 40, reps: 10 }, { kind: 'normal', weightKg: 60, reps: 8 }, { kind: 'normal', weightKg: 60, reps: 7 }] },
    { name: 'Push Up', sets: [{ kind: 'failure', reps: 20 }] },
    { name: 'Plank', sets: [{ kind: 'normal', durationSeconds: 60 }] },
  ],
  ...over,
})
