package app.healthmonitor.companion.model

import org.json.JSONArray
import org.json.JSONObject
import java.time.Duration
import java.time.OffsetDateTime

enum class SetKind(val wire: String, val badge: String, val label: String) {
    WARMUP("warmup", "W", "Warm-up"), NORMAL("normal", "", "Working set"), DROP("drop", "D", "Drop set"), FAILURE("failure", "F", "To failure");
    companion object { fun of(wire: String?) = entries.firstOrNull { it.wire == wire } ?: NORMAL }
}

/** How an exercise is measured: weight × reps, reps only (bodyweight), or time held. */
enum class Tracking { WEIGHT_REPS, REPS, DURATION }

data class LoggedSet(
    val kind: SetKind = SetKind.NORMAL,
    val weightKg: Double? = null,
    val reps: Int? = null,
    val durationSeconds: Int? = null,
    val done: Boolean = false,
    val completedAt: String? = null,
) {
    /** Enough has been entered for this set to count once it is ticked. */
    fun complete(tracking: Tracking) = when (tracking) {
        Tracking.WEIGHT_REPS, Tracking.REPS -> (reps ?: 0) > 0
        Tracking.DURATION -> (durationSeconds ?: 0) > 0
    }
}

data class LoggedExercise(val name: String, val muscle: String?, val tracking: Tracking, val sets: List<LoggedSet>)

data class Workout(
    val id: String,
    val name: String,
    val startedAt: String,
    val endedAt: String? = null,
    val exercises: List<LoggedExercise> = emptyList(),
    val synced: Boolean = false,
    val syncError: String? = null,
) {
    val workingSets get() = exercises.sumOf { e -> e.sets.count { it.done && it.kind != SetKind.WARMUP } }
    val volumeKg get() = exercises.sumOf { e -> e.sets.filter { it.done && it.kind != SetKind.WARMUP }.sumOf { (it.weightKg ?: 0.0) * (it.reps ?: 0) } }
    fun durationSeconds(now: OffsetDateTime = OffsetDateTime.now()): Long =
        Duration.between(OffsetDateTime.parse(startedAt), endedAt?.let(OffsetDateTime::parse) ?: now).seconds.coerceAtLeast(0)
}

fun formatKg(value: Double): String = if (value % 1.0 == 0.0) value.toLong().toString() else "%.2f".format(java.util.Locale.ROOT, value).trimEnd('0').trimEnd('.')
fun formatDuration(seconds: Long): String {
    val h = seconds / 3600; val m = (seconds % 3600) / 60; val s = seconds % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}
fun formatVolume(kg: Double): String = "%,d kg".format(Math.round(kg))

// ---- JSON: storage keeps everything; the wire format is what Health Monitor validates (schemaVersion 1). ----

private fun JSONObject.optStringOrNull(key: String) = if (has(key) && !isNull(key)) getString(key) else null
private fun JSONObject.optDoubleOrNull(key: String) = if (has(key) && !isNull(key)) getDouble(key) else null
private fun JSONObject.optIntOrNull(key: String) = if (has(key) && !isNull(key)) getInt(key) else null

fun LoggedSet.toJson(wire: Boolean): JSONObject = JSONObject().apply {
    put("kind", kind.wire)
    weightKg?.let { put("weightKg", it) }
    reps?.let { put("reps", it) }
    durationSeconds?.let { put("durationSeconds", it) }
    completedAt?.let { put("completedAt", it) }
    if (!wire) put("done", done)
}

fun Workout.toStorageJson(): JSONObject = JSONObject().apply {
    put("id", id); put("name", name); put("startedAt", startedAt); endedAt?.let { put("endedAt", it) }
    put("synced", synced); syncError?.let { put("syncError", it) }
    put("exercises", JSONArray(exercises.map { e ->
        JSONObject().apply {
            put("name", e.name); e.muscle?.let { put("muscle", it) }; put("tracking", e.tracking.name)
            put("sets", JSONArray(e.sets.map { it.toJson(wire = false) }))
        }
    }))
}

fun workoutFromStorage(json: JSONObject): Workout = Workout(
    id = json.getString("id"),
    name = json.optString("name", "Workout"),
    startedAt = json.getString("startedAt"),
    endedAt = json.optStringOrNull("endedAt"),
    synced = json.optBoolean("synced", false),
    syncError = json.optStringOrNull("syncError"),
    exercises = json.optJSONArray("exercises")?.let { list ->
        (0 until list.length()).map { i ->
            val e = list.getJSONObject(i)
            LoggedExercise(
                name = e.getString("name"),
                muscle = e.optStringOrNull("muscle"),
                tracking = runCatching { Tracking.valueOf(e.optString("tracking")) }.getOrDefault(Tracking.WEIGHT_REPS),
                sets = e.optJSONArray("sets")?.let { sets ->
                    (0 until sets.length()).map { j ->
                        val s = sets.getJSONObject(j)
                        LoggedSet(SetKind.of(s.optStringOrNull("kind")), s.optDoubleOrNull("weightKg"), s.optIntOrNull("reps"), s.optIntOrNull("durationSeconds"), s.optBoolean("done", false), s.optStringOrNull("completedAt"))
                    }
                } ?: emptyList(),
            )
        }
    } ?: emptyList(),
)

/** The workout exactly as Health Monitor's validateWorkout() expects it. Only ticked sets are sent. */
fun Workout.toWireJson(): JSONObject = JSONObject().apply {
    put("schemaVersion", 1); put("id", id); put("name", name.ifBlank { "Workout" })
    put("startedAt", startedAt); put("endedAt", endedAt ?: OffsetDateTime.now().toString())
    put("exercises", JSONArray(exercises.mapNotNull { e ->
        val done = e.sets.filter { it.done }
        if (done.isEmpty()) null else JSONObject().apply {
            put("name", e.name); e.muscle?.let { put("muscle", it) }
            put("sets", JSONArray(done.map { it.toJson(wire = true) }))
        }
    }))
}
