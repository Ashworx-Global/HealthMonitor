package app.healthmonitor.companion.sync

import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.Workout
import org.json.JSONArray
import org.json.JSONObject

// What a sync does to the lists on the phone, kept apart from the network and the screens so it can be tested.

/** The most the computer accepts in one request; see PhoneSync.cs. */
const val MAX_WORKOUTS = 50
const val MAX_NUTRITION = 200
const val MAX_DELETIONS = 200

/** Something deleted here that the computer may still have. [kind] is "workout" or "nutrition"; [at] tells the computer which day to look in. */
data class Deletion(val kind: String, val id: String, val at: String)

fun Deletion.toJson(): JSONObject = JSONObject().put("kind", kind).put("id", id).put("at", at)
fun deletionsToJson(list: List<Deletion>): JSONArray = JSONArray(list.map { it.toJson() })
fun deletionsFromJson(list: JSONArray): List<Deletion> =
    (0 until list.length()).map { i -> list.getJSONObject(i).let { Deletion(it.getString("kind"), it.getString("id"), it.getString("at")) } }

/**
 * Marks workouts as archived, or as refused, after an upload. One that was edited while it was being sent is left
 * waiting: the computer has the old version, so the new one must still go.
 */
fun workoutsAfterUpload(current: List<Workout>, sent: List<Workout>, results: Map<String, String?>): List<Workout> {
    val sentById = sent.associateBy { it.id }
    fun Workout.content() = copy(synced = false, syncError = null)
    return current.map { w ->
        if (!results.containsKey(w.id) || sentById[w.id]?.content() != w.content()) w
        else results[w.id].let { error -> w.copy(synced = error == null, syncError = error) }
    }
}

/** The same for food and drink. */
fun nutritionAfterUpload(current: List<NutritionEntry>, results: Map<String, String?>): List<NutritionEntry> =
    current.map { n -> if (results.containsKey(n.id)) results[n.id].let { error -> n.copy(synced = error == null, syncError = error) } else n }

/**
 * Is the app on the computer newer than this one? Goes by build number, so an update that was offered but not
 * installed is offered again. [alreadyTriedSha] is only for a computer too old to say which build it has.
 */
fun isNewerApp(update: PendingUpdate, installedCode: Long, alreadyTriedSha: String?): Boolean =
    if (update.versionCode > 0) update.versionCode > installedCode else update.sha256 != alreadyTriedSha
