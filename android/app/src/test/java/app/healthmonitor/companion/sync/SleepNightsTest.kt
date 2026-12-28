package app.healthmonitor.companion.sync

import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.Instant
import java.time.ZoneOffset

class SleepNightsTest {
    private val night = SleepNight(
        "hc-1", Instant.parse("2026-12-27T22:30:00Z"), Instant.parse("2026-12-28T06:30:00Z"), ZoneOffset.ofHours(2),
        listOf(
            SleepPart("deep", Instant.parse("2026-12-27T23:00:00Z"), Instant.parse("2026-12-28T00:30:00Z")),
            SleepPart("awake", Instant.parse("2026-12-28T00:30:00Z"), Instant.parse("2026-12-28T00:50:00Z")),
            SleepPart("light", Instant.parse("2026-12-28T00:50:00Z"), Instant.parse("2026-12-28T06:30:00Z")),
        ),
    )

    @Test fun stagesMapToTheWordsTheComputerStores() {
        assertEquals(listOf("awake", "light", "deep", "rem", "sleeping", "sleeping", "awake", "awake"), listOf(1, 4, 5, 6, 2, 0, 3, 7).map(::sleepStageName))
    }

    @Test fun wireJsonCarriesTheLocalOffsetAndStages() {
        val json = night.toWireJson()
        assertEquals("hc-1", json.getString("id"))
        assertEquals("2026-12-28T00:30+02:00", json.getString("startedAt")) // ISO form that /v1/sleep accepts
        assertEquals(3, json.getJSONArray("stages").length())
        assertEquals("deep", json.getJSONArray("stages").getJSONObject(0).getString("stage"))
    }

    @Test fun asleepTimeLeavesOutAwake() = assertEquals(430L, night.asleepMinutes())

    @Test fun aNightWithNoStagesCountsWhole() = assertEquals(480L, night.copy(parts = emptyList()).asleepMinutes())
}
