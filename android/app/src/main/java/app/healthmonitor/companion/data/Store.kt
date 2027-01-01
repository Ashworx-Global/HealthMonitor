package app.healthmonitor.companion.data

import android.content.Context
import android.util.AtomicFile
import app.healthmonitor.companion.model.DEFAULT_NUTRITION_LIBRARY
import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.NutritionLibrary
import app.healthmonitor.companion.model.Workout
import app.healthmonitor.companion.model.nutritionEntryFromStorage
import app.healthmonitor.companion.model.nutritionLibraryFromJson
import app.healthmonitor.companion.model.toStorageJson
import app.healthmonitor.companion.model.workoutFromStorage
import app.healthmonitor.companion.sync.Deletion
import app.healthmonitor.companion.sync.Pairing
import app.healthmonitor.companion.sync.deletionsFromJson
import app.healthmonitor.companion.sync.deletionsToJson
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Workouts live in the app's private storage as JSON; writes are atomic so a crash never corrupts history. */
class Store(context: Context) {
    private val dir = context.filesDir
    private val prefs = context.getSharedPreferences("healthmonitor", Context.MODE_PRIVATE)

    private fun read(name: String): String? = runCatching { AtomicFile(File(dir, name)).readFully().toString(Charsets.UTF_8) }.getOrNull()
    private fun write(name: String, text: String?) {
        val file = AtomicFile(File(dir, name))
        if (text == null) { file.delete(); return }
        val out = file.startWrite()
        try { out.write(text.toByteArray(Charsets.UTF_8)); file.finishWrite(out) } catch (e: Exception) { file.failWrite(out); throw e }
    }

    fun history(): List<Workout> = read("history.json")?.let { text ->
        val list = JSONArray(text)
        (0 until list.length()).mapNotNull { runCatching { workoutFromStorage(list.getJSONObject(it)) }.getOrNull() }
    } ?: emptyList()
    fun saveHistory(workouts: List<Workout>) = write("history.json", JSONArray(workouts.map { it.toStorageJson() }).toString())

    fun active(): Workout? = read("active.json")?.let { runCatching { workoutFromStorage(JSONObject(it)) }.getOrNull() }
    fun saveActive(workout: Workout?) = write("active.json", workout?.toStorageJson()?.toString())

    /** Deleted here but not yet on the computer. */
    fun deletions(): List<Deletion> = read("deletions.json")?.let { runCatching { deletionsFromJson(JSONArray(it)) }.getOrNull() } ?: emptyList()
    fun saveDeletions(list: List<Deletion>) = write("deletions.json", if (list.isEmpty()) null else deletionsToJson(list).toString())

    fun customExercises(): List<ExerciseDef> = prefs.getString("custom", null)?.let { text ->
        val list = JSONArray(text)
        (0 until list.length()).map { i -> list.getJSONObject(i).let { ExerciseDef(it.getString("name"), it.optString("muscle", "Other"), runCatching { app.healthmonitor.companion.model.Tracking.valueOf(it.optString("tracking")) }.getOrDefault(app.healthmonitor.companion.model.Tracking.WEIGHT_REPS)) } }
    } ?: emptyList()
    fun saveCustomExercises(list: List<ExerciseDef>) = prefs.edit().putString("custom", JSONArray(list.map { JSONObject().put("name", it.name).put("muscle", it.muscle).put("tracking", it.tracking.name) }).toString()).apply()

    fun nutritionHistory(): List<NutritionEntry> = read("nutrition-history.json")?.let { text ->
        val list = JSONArray(text)
        (0 until list.length()).mapNotNull { runCatching { nutritionEntryFromStorage(list.getJSONObject(it)) }.getOrNull() }
    } ?: emptyList()
    fun saveNutritionHistory(entries: List<NutritionEntry>) = write("nutrition-history.json", JSONArray(entries.map { it.toStorageJson() }).toString())

    fun nutritionLibrary(): NutritionLibrary = read("nutrition-library.json")?.let { runCatching { nutritionLibraryFromJson(JSONObject(it)) }.getOrNull() } ?: DEFAULT_NUTRITION_LIBRARY
    fun saveNutritionLibrary(library: NutritionLibrary) = write("nutrition-library.json", library.toStorageJson().toString())

    var restSeconds: Int
        get() = prefs.getInt("rest", 90)
        set(value) = prefs.edit().putInt("rest", value).apply()

    /** Whether the phone has been asked to allow notifications, so it is asked only once. */
    var askedForNotifications: Boolean
        get() = prefs.getBoolean("askedForNotifications", false)
        set(value) = prefs.edit().putBoolean("askedForNotifications", value).apply()

    /** sha256 of the build this phone last downloaded from the computer. Only used with a computer too old to give a build number. */
    var installedUpdateSha: String?
        get() = prefs.getString("installedUpdateSha", null)
        set(value) = prefs.edit().putString("installedUpdateSha", value).apply()

    fun pairing(): Pairing? {
        val token = prefs.getString("token", null) ?: return null
        return Pairing(prefs.getString("host", null) ?: return null, prefs.getInt("port", 47321), token, prefs.getString("serverId", "") ?: "", prefs.getString("serverName", "Computer") ?: "Computer")
    }
    fun savePairing(p: Pairing?) {
        val e = prefs.edit()
        if (p == null) e.remove("token").remove("host").remove("port").remove("serverId").remove("serverName")
        else e.putString("token", p.token).putString("host", p.host).putInt("port", p.port).putString("serverId", p.serverId).putString("serverName", p.serverName)
        e.apply()
    }
}
