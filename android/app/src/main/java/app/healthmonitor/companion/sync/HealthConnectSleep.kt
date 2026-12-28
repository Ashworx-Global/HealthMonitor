package app.healthmonitor.companion.sync

import android.content.Context
import androidx.health.connect.client.HealthConnectClient
import androidx.health.connect.client.permission.HealthPermission
import androidx.health.connect.client.records.SleepSessionRecord
import androidx.health.connect.client.request.ReadRecordsRequest
import androidx.health.connect.client.time.TimeRangeFilter
import java.time.Instant
import java.time.ZoneOffset
import java.time.temporal.ChronoUnit

/**
 * Reads sleep from Android's Health Connect, where Garmin Connect writes the watch's nights once the phone has
 * synced. This is the only place the Forerunner's sleep stages are available: the watch's own file holds none.
 * Read-only, and only sleep.
 */
object HealthConnectSleep {
    val permissions = setOf(HealthPermission.getReadPermission(SleepSessionRecord::class))

    enum class Availability { READY, NEEDS_INSTALL_OR_UPDATE, UNSUPPORTED }

    fun availability(context: Context): Availability = when (HealthConnectClient.getSdkStatus(context)) {
        HealthConnectClient.SDK_AVAILABLE -> Availability.READY
        HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> Availability.NEEDS_INSTALL_OR_UPDATE
        else -> Availability.UNSUPPORTED
    }

    suspend fun hasPermission(context: Context): Boolean =
        availability(context) == Availability.READY &&
            HealthConnectClient.getOrCreate(context).permissionController.getGrantedPermissions().containsAll(permissions)

    /** Nights that ended in the last [days] days, oldest first. Health Connect only releases the 30 days before permission was given. */
    suspend fun read(context: Context, days: Long = 14): List<SleepNight> {
        val client = HealthConnectClient.getOrCreate(context)
        val now = Instant.now()
        val nights = mutableListOf<SleepNight>()
        var pageToken: String? = null
        do {
            val response = client.readRecords(
                ReadRecordsRequest(SleepSessionRecord::class, TimeRangeFilter.between(now.minus(days, ChronoUnit.DAYS), now), pageToken = pageToken)
            )
            for (record in response.records) {
                // A night still being recorded has no sensible end yet, and one with no length tells us nothing.
                if (record.endTime <= record.startTime || record.endTime.isAfter(now.plusSeconds(60))) continue
                nights += SleepNight(
                    id = record.metadata.id, start = record.startTime, end = record.endTime,
                    zone = record.endZoneOffset ?: record.startZoneOffset ?: ZoneOffset.UTC,
                    parts = record.stages.filter { it.endTime > it.startTime }.map { SleepPart(sleepStageName(it.stage), it.startTime, it.endTime) },
                )
            }
            pageToken = response.pageToken
        } while (pageToken != null)
        return nights.sortedBy { it.start }
    }
}
