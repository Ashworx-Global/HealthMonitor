package app.healthmonitor.companion.sync

import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.time.temporal.ChronoUnit

/** One stretch of a night in a single stage, as Health Monitor wants it: awake, light, deep, rem or sleeping. */
data class SleepPart(val stage: String, val start: Instant, val end: Instant)

/** One night's sleep as read from Health Connect. [id] is Health Connect's own id, so sending it twice never duplicates it. */
data class SleepNight(val id: String, val start: Instant, val end: Instant, val zone: ZoneOffset, val parts: List<SleepPart>)

/** Health Connect's stage numbers (SleepSessionRecord.STAGE_TYPE_*) mapped to the words Health Monitor stores. */
fun sleepStageName(type: Int): String = when (type) {
    1, 3, 7 -> "awake"      // awake, out of bed, awake in bed
    4 -> "light"
    5 -> "deep"
    6 -> "rem"
    else -> "sleeping"      // plain "sleeping" or unknown: asleep, but the source did not say how deeply
}

private fun Instant.wire(zone: ZoneOffset): String = OffsetDateTime.ofInstant(truncatedTo(ChronoUnit.SECONDS), zone).toString()

/** The night exactly as Health Monitor's /v1/sleep expects it. */
fun SleepNight.toWireJson(): JSONObject = JSONObject().apply {
    put("id", id); put("startedAt", start.wire(zone)); put("endedAt", end.wire(zone))
    put("stages", JSONArray(parts.map { JSONObject().put("stage", it.stage).put("startedAt", it.start.wire(zone)).put("endedAt", it.end.wire(zone)) }))
}

/** "7 h 12 min asleep" for the status line. Awake time is left out, as it is on the computer. */
fun SleepNight.asleepMinutes(): Long =
    if (parts.isEmpty()) ChronoUnit.MINUTES.between(start, end)
    else parts.filter { it.stage != "awake" }.sumOf { ChronoUnit.MINUTES.between(it.start, it.end) }

val ZONE_UTC: ZoneOffset = ZoneOffset.UTC
