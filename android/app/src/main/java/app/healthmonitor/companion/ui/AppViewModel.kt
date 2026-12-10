package app.healthmonitor.companion.ui

import android.app.Application
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.healthmonitor.companion.data.ExerciseDef
import app.healthmonitor.companion.data.ExerciseLibrary
import app.healthmonitor.companion.data.Store
import app.healthmonitor.companion.model.LoggedExercise
import app.healthmonitor.companion.model.LoggedSet
import app.healthmonitor.companion.model.SetKind
import app.healthmonitor.companion.model.Workout
import app.healthmonitor.companion.sync.FoundComputer
import app.healthmonitor.companion.sync.Pairing
import app.healthmonitor.companion.sync.SyncClient
import app.healthmonitor.companion.sync.SyncException
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.LocalTime
import java.time.OffsetDateTime
import java.util.UUID

sealed interface Screen {
    data object Home : Screen
    data object ActiveWorkout : Screen
    data object PickExercise : Screen
    data object Pair : Screen
    data class Detail(val id: String) : Screen
    data class EditWorkout(val id: String) : Screen
}

class AppViewModel(app: Application) : AndroidViewModel(app) {
    private val store = Store(app)

    var screen by mutableStateOf<Screen>(Screen.Home); private set
    var history by mutableStateOf(store.history()); private set
    var active by mutableStateOf(store.active()); private set
    /** A finished workout being corrected; null outside the edit screen. */
    var editing by mutableStateOf<Workout?>(null); private set
    var pairing by mutableStateOf(store.pairing()); private set
    var custom by mutableStateOf(store.customExercises()); private set
    var syncing by mutableStateOf(false); private set
    var syncMessage by mutableStateOf<String?>(null); private set
    var restSeconds by mutableStateOf(store.restSeconds); private set
    /** Wall-clock end of the running rest timer, or null. */
    var restEndsAt by mutableStateOf<Long?>(null); private set
    var restTotal by mutableStateOf(0); private set

    // Pairing screen state
    var found by mutableStateOf<List<FoundComputer>>(emptyList()); private set
    var searching by mutableStateOf(false); private set
    var pairMessage by mutableStateOf<String?>(null); private set
    var pairBusy by mutableStateOf(false); private set

    val pending get() = history.count { !it.synced }
    val exercises: List<ExerciseDef> get() = (custom + ExerciseLibrary.all).distinctBy { it.name.lowercase() }

    init { if (pairing != null && pending > 0) sync() }

    fun go(to: Screen) { screen = to; if (to == Screen.Pair) { pairMessage = null; if (found.isEmpty()) discover() } }
    fun back() {
        val current = screen
        screen = when (current) {
            Screen.PickExercise -> editing?.let { Screen.EditWorkout(it.id) } ?: Screen.ActiveWorkout
            is Screen.EditWorkout -> { editing = null; Screen.Detail(current.id) }
            else -> Screen.Home
        }
    }

    // ---------- Workout ----------
    private fun defaultName(): String = when (LocalTime.now().hour) { in 4..11 -> "Morning workout"; in 12..16 -> "Afternoon workout"; else -> "Evening workout" }

    fun startWorkout(template: Workout? = null) {
        if (active == null) {
            val exercises = template?.exercises?.map { e -> e.copy(sets = e.sets.map { it.copy(done = false, completedAt = null) }) } ?: emptyList()
            applyActive(Workout(UUID.randomUUID().toString(), template?.name ?: defaultName(), OffsetDateTime.now().withNano(0).toString(), exercises = exercises))
        }
        screen = Screen.ActiveWorkout
    }
    private fun applyActive(w: Workout?) { active = w; store.saveActive(w) }
    private fun edit(transform: (Workout) -> Workout) { active?.let { applyActive(transform(it)) } }
    private fun editExercise(index: Int, transform: (LoggedExercise) -> LoggedExercise) = edit { w -> w.copy(exercises = w.exercises.mapIndexed { i, e -> if (i == index) transform(e) else e }) }

    fun rename(name: String) = edit { it.copy(name = name.take(80)) }
    fun addExercise(def: ExerciseDef) {
        val editingId = editing?.id
        val previous = previousSets(def.name)
        val sets = if (previous.isNotEmpty()) previous.map { LoggedSet(kind = it.kind, done = editingId != null) } else listOf(LoggedSet(done = editingId != null))
        if (editingId != null) {
            editEditing { it.copy(exercises = it.exercises + LoggedExercise(def.name, def.muscle, def.tracking, sets)) }
            screen = Screen.EditWorkout(editingId)
        } else {
            edit { it.copy(exercises = it.exercises + LoggedExercise(def.name, def.muscle, def.tracking, sets)) }
            screen = Screen.ActiveWorkout
        }
    }
    fun addCustomExercise(def: ExerciseDef) {
        custom = (listOf(def) + custom).distinctBy { it.name.lowercase() }
        store.saveCustomExercises(custom)
        addExercise(def)
    }
    fun removeExercise(index: Int) = edit { w -> w.copy(exercises = w.exercises.filterIndexed { i, _ -> i != index }) }
    fun moveExercise(index: Int, by: Int) = edit { w ->
        val to = index + by
        if (to !in w.exercises.indices) w else w.copy(exercises = w.exercises.toMutableList().apply { add(to, removeAt(index)) })
    }
    fun addSet(index: Int) = editExercise(index) { e -> val last = e.sets.lastOrNull(); e.copy(sets = e.sets + LoggedSet(kind = if (last?.kind == app.healthmonitor.companion.model.SetKind.WARMUP) app.healthmonitor.companion.model.SetKind.NORMAL else last?.kind ?: app.healthmonitor.companion.model.SetKind.NORMAL, weightKg = last?.weightKg, reps = last?.reps, durationSeconds = last?.durationSeconds)) }
    fun updateSet(index: Int, set: Int, value: LoggedSet) = editExercise(index) { e -> e.copy(sets = e.sets.mapIndexed { j, s -> if (j == set) value else s }) }
    fun removeSet(index: Int, set: Int) = editExercise(index) { e -> e.copy(sets = e.sets.filterIndexed { j, _ -> j != set }) }

    /** Tick a set: fills blanks from last time, then starts the rest timer. Returns false if there is nothing to log. */
    fun toggleDone(index: Int, set: Int): Boolean {
        val exercise = active?.exercises?.getOrNull(index) ?: return false
        val current = exercise.sets.getOrNull(set) ?: return false
        if (current.done) { updateSet(index, set, current.copy(done = false, completedAt = null)); return true }
        val prev = previousSets(exercise.name).getOrNull(set)
        val filled = current.copy(weightKg = current.weightKg ?: prev?.weightKg, reps = current.reps ?: prev?.reps, durationSeconds = current.durationSeconds ?: prev?.durationSeconds)
        if (!filled.complete(exercise.tracking)) return false
        updateSet(index, set, filled.copy(done = true, completedAt = OffsetDateTime.now().withNano(0).toString()))
        startRest()
        return true
    }

    /** The sets logged for this exercise in the most recent finished workout. */
    fun previousSets(name: String): List<LoggedSet> =
        history.firstNotNullOfOrNull { w -> w.exercises.firstOrNull { it.name.equals(name, ignoreCase = true) }?.sets?.filter { it.done }?.takeIf { it.isNotEmpty() } } ?: emptyList()

    fun discardWorkout() { applyActive(null); restEndsAt = null; screen = Screen.Home }

    /** Keep only ticked sets; exercises with none are dropped. Returns false if nothing was ticked. */
    fun finishWorkout(): Boolean {
        val w = active ?: return false
        val exercises = w.exercises.map { e -> e.copy(sets = e.sets.filter { it.done }) }.filter { it.sets.isNotEmpty() }
        if (exercises.isEmpty()) return false
        val done = w.copy(exercises = exercises, endedAt = OffsetDateTime.now().withNano(0).toString(), name = w.name.ifBlank { defaultName() })
        saveHistory(listOf(done) + history)
        applyActive(null); restEndsAt = null
        screen = Screen.Detail(done.id)
        sync()
        return true
    }
    fun deleteWorkout(id: String) { saveHistory(history.filterNot { it.id == id }); screen = Screen.Home }
    private fun saveHistory(list: List<Workout>) { history = list; store.saveHistory(list) }

    // ---------- Editing a finished workout (e.g. to correct it after an app issue) ----------
    fun startEditingWorkout(id: String) {
        val w = history.firstOrNull { it.id == id } ?: return
        editing = w
        screen = Screen.EditWorkout(id)
    }
    private fun editEditing(transform: (Workout) -> Workout) { editing?.let { editing = transform(it) } }
    private fun editEditingExercise(index: Int, transform: (LoggedExercise) -> LoggedExercise) =
        editEditing { w -> w.copy(exercises = w.exercises.mapIndexed { i, e -> if (i == index) transform(e) else e }) }

    fun renameEditing(name: String) = editEditing { it.copy(name = name.take(80)) }
    fun removeExerciseEditing(index: Int) = editEditing { w -> w.copy(exercises = w.exercises.filterIndexed { i, _ -> i != index }) }
    fun moveExerciseEditing(index: Int, by: Int) = editEditing { w ->
        val to = index + by
        if (to !in w.exercises.indices) w else w.copy(exercises = w.exercises.toMutableList().apply { add(to, removeAt(index)) })
    }
    fun addSetEditing(index: Int) = editEditingExercise(index) { e ->
        val last = e.sets.lastOrNull()
        e.copy(sets = e.sets + LoggedSet(kind = if (last?.kind == SetKind.WARMUP) SetKind.NORMAL else last?.kind ?: SetKind.NORMAL, weightKg = last?.weightKg, reps = last?.reps, durationSeconds = last?.durationSeconds, done = true))
    }
    fun updateSetEditing(index: Int, set: Int, value: LoggedSet) = editEditingExercise(index) { e -> e.copy(sets = e.sets.mapIndexed { j, s -> if (j == set) value else s }) }
    fun removeSetEditing(index: Int, set: Int) = editEditingExercise(index) { e -> e.copy(sets = e.sets.filterIndexed { j, _ -> j != set }) }

    /** Keep only sets with enough entered to count, mark the workout unsynced, and re-send it. Returns false if nothing would be left. */
    fun saveEditing(): Boolean {
        val w = editing ?: return false
        val exercises = w.exercises.map { e -> e.copy(sets = e.sets.filter { it.complete(e.tracking) }.map { it.copy(done = true) }) }.filter { it.sets.isNotEmpty() }
        if (exercises.isEmpty()) return false
        val saved = w.copy(exercises = exercises, name = w.name.ifBlank { defaultName() }, synced = false, syncError = null)
        saveHistory(history.map { if (it.id == saved.id) saved else it })
        editing = null
        screen = Screen.Detail(saved.id)
        sync()
        return true
    }

    // ---------- Rest timer ----------
    private var restJob: Job? = null
    fun startRest(seconds: Int = restSeconds) {
        restTotal = seconds
        restEndsAt = System.currentTimeMillis() + seconds * 1000L
        restJob?.cancel()
        restJob = viewModelScope.launch {
            while (true) {
                val end = restEndsAt ?: return@launch
                val left = end - System.currentTimeMillis()
                if (left <= 0) { restEndsAt = null; buzz(); return@launch }
                delay(minOf(left, 500))
            }
        }
    }
    fun adjustRest(bySeconds: Int) {
        val end = restEndsAt ?: return
        restEndsAt = (end + bySeconds * 1000L).coerceAtLeast(System.currentTimeMillis() + 1000)
        restTotal = (restTotal + bySeconds).coerceAtLeast(5)
    }
    fun skipRest() { restJob?.cancel(); restEndsAt = null }
    fun setDefaultRest(seconds: Int) { restSeconds = seconds.coerceIn(15, 600); store.restSeconds = restSeconds }
    private fun buzz() {
        val vibrator = getApplication<Application>().getSystemService(Vibrator::class.java) ?: return
        if (vibrator.hasVibrator()) vibrator.vibrate(VibrationEffect.createWaveform(longArrayOf(0, 250, 150, 250), -1))
    }

    // ---------- Pairing & sync ----------
    private fun deviceName(): String {
        val app = getApplication<Application>()
        return Settings.Global.getString(app.contentResolver, "device_name")?.takeIf { it.isNotBlank() } ?: "${Build.MANUFACTURER} ${Build.MODEL}"
    }

    fun discover() {
        if (searching) return
        searching = true
        viewModelScope.launch {
            found = runCatching { SyncClient.discover() }.getOrDefault(emptyList())
            searching = false
        }
    }

    fun pair(host: String, port: Int, code: String) {
        pairBusy = true; pairMessage = null
        viewModelScope.launch {
            try {
                val p = SyncClient.pair(host.trim(), port, code.filter(Char::isDigit), deviceName())
                pairing = p; store.savePairing(p)
                pairMessage = null
                screen = Screen.Home
                sync()
            } catch (e: SyncException) { pairMessage = e.message }
            catch (e: Exception) { pairMessage = "Pairing failed: ${e.message}" }
            pairBusy = false
        }
    }
    fun unpair() { pairing = null; store.savePairing(null); syncMessage = null }

    /** Send every workout not yet archived. If the computer's address changed, find it again on the Wi-Fi. */
    fun sync() {
        val p = pairing ?: run { syncMessage = "Pair with Health Monitor to back up your workouts."; return }
        if (syncing) return
        val todo = history.filter { !it.synced }
        syncing = true
        viewModelScope.launch {
            try {
                if (todo.isEmpty()) { SyncClient.check(p); syncMessage = "Connected to ${p.serverName}."; return@launch }
                val results = try { SyncClient.upload(p, todo) } catch (e: SyncException) {
                    val moved = runCatching { SyncClient.discover() }.getOrDefault(emptyList()).firstOrNull { it.serverId == p.serverId && it.host != p.host } ?: throw e
                    val updated = p.copy(host = moved.host, port = moved.port)
                    pairing = updated; store.savePairing(updated)
                    SyncClient.upload(updated, todo)
                }
                saveHistory(history.map { w -> if (results.containsKey(w.id)) { val error = results[w.id]; w.copy(synced = error == null, syncError = error) } else w })
                val failed = results.values.count { it != null }
                syncMessage = if (failed == 0) "Backed up ${results.size} ${if (results.size == 1) "workout" else "workouts"} to ${pairing?.serverName}." else "$failed ${if (failed == 1) "workout was" else "workouts were"} not accepted — open it to see why."
            } catch (e: SyncException) {
                syncMessage = e.message
                if (e.message?.contains("no longer paired") == true) unpair()
            } catch (e: Exception) { syncMessage = "Sync failed: ${e.message}" }
            finally { syncing = false }
        }
    }
}
