package app.healthmonitor.companion.sync

import app.healthmonitor.companion.model.LoggedExercise
import app.healthmonitor.companion.model.LoggedSet
import app.healthmonitor.companion.model.NutritionCategory
import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.Tracking
import app.healthmonitor.companion.model.Workout
import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class SyncRulesTest {
    private fun workout(id: String, kg: Double = 60.0) = Workout(
        id, "Push day", "2026-12-28T17:00:00+02:00", "2026-12-28T18:00:00+02:00",
        listOf(LoggedExercise("Bench Press (Barbell)", "Chest", Tracking.WEIGHT_REPS, listOf(LoggedSet(weightKg = kg, reps = 8, done = true)))),
    )
    private fun food(id: String) = NutritionEntry(id, "Toast", NutritionCategory.FOOD, "2026-12-28T08:00:00+02:00")

    @Test fun anAcceptedWorkoutIsMarkedArchived() {
        val w = workout("a")
        assertTrue(workoutsAfterUpload(listOf(w), listOf(w), mapOf("a" to null)).single().synced)
    }

    @Test fun aWorkoutEditedWhileItWasSentStillHasToGo() {
        val edited = workout("a", kg = 65.0)
        val after = workoutsAfterUpload(listOf(edited), listOf(workout("a")), mapOf("a" to null)).single()
        assertFalse(after.synced)
        assertEquals(65.0, after.exercises[0].sets[0].weightKg!!, 0.0)
    }

    @Test fun aWorkoutDeletedWhileItWasSentDoesNotComeBack() =
        assertEquals(emptyList<Workout>(), workoutsAfterUpload(emptyList(), listOf(workout("a")), mapOf("a" to null)))

    @Test fun aRetryAfterARefusalCanSucceed() {
        val refused = workout("a").copy(syncError = "Too long")
        assertEquals(workout("a").copy(synced = true), workoutsAfterUpload(listOf(refused), listOf(refused), mapOf("a" to null)).single())
    }

    @Test fun aRefusedItemKeepsItsReasonAndOthersAreUntouched() {
        val after = nutritionAfterUpload(listOf(food("a"), food("b"), food("c")), mapOf("a" to "No name", "b" to null))
        assertEquals("No name", after[0].syncError); assertFalse(after[0].synced)
        assertTrue(after[1].synced)
        assertEquals(food("c"), after[2])
    }

    @Test fun deletionsSurviveBeingSaved() {
        val list = listOf(Deletion("workout", "a", "2026-12-28T17:00:00+02:00"), Deletion("nutrition", "b", "2026-12-28T08:00:00+02:00"))
        assertEquals(list, deletionsFromJson(JSONArray(deletionsToJson(list).toString())))
    }

    @Test fun anUpdateIsOfferedUntilItIsInstalled() {
        val update = PendingUpdate("abc", 1, "", versionCode = 42)
        assertTrue("still offered after a cancelled install", isNewerApp(update, installedCode = 41, alreadyTriedSha = "abc"))
        assertFalse(isNewerApp(update, installedCode = 42, alreadyTriedSha = null))
        assertFalse("never an older one", isNewerApp(update, installedCode = 43, alreadyTriedSha = null))
    }

    @Test fun aComputerThatGivesNoBuildNumberIsJudgedByTheFile() {
        val update = PendingUpdate("abc", 1, "")
        assertTrue(isNewerApp(update, 41, null))
        assertFalse(isNewerApp(update, 41, "abc"))
    }
}
