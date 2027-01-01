package app.healthmonitor.companion.ui

import android.app.Application
import android.os.Build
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
import app.healthmonitor.companion.model.MealTemplate
import app.healthmonitor.companion.model.NutritionCategory
import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.NutritionPreset
import app.healthmonitor.companion.model.ServingOption
import app.healthmonitor.companion.model.SetKind
import app.healthmonitor.companion.model.Workout
import app.healthmonitor.companion.rest.RestTimer
import app.healthmonitor.companion.sync.Deletion
import app.healthmonitor.companion.sync.FoundComputer
import app.healthmonitor.companion.sync.HealthConnectSleep
import app.healthmonitor.companion.sync.MAX_DELETIONS
import app.healthmonitor.companion.sync.MAX_NUTRITION
import app.healthmonitor.companion.sync.MAX_WORKOUTS
import app.healthmonitor.companion.sync.asleepMinutes
import app.healthmonitor.companion.sync.isNewerApp
import app.healthmonitor.companion.sync.nutritionAfterUpload
import app.healthmonitor.companion.sync.workoutsAfterUpload
import app.healthmonitor.companion.sync.Pairing
import app.healthmonitor.companion.sync.PendingUpdate
import app.healthmonitor.companion.sync.SyncClient
import app.healthmonitor.companion.sync.SyncException
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File
import java.time.LocalTime
import java.time.OffsetDateTime
import java.util.UUID

sealed interface Screen {
    data object Home : Screen
    data object FoodHome : Screen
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

    // ---------- Food & drink ----------
    var nutritionHistory by mutableStateOf(store.nutritionHistory()); private set
    var nutritionLibrary by mutableStateOf(store.nutritionLibrary()); private set
    val nutritionPending get() = nutritionHistory.count { !it.synced }

    // ---------- Sleep from Health Connect ----------
    var sleepMessage by mutableStateOf<String?>(null); private set

    /** The "Sync sleep" button: asks for read access first if it has not been given, then syncs everything. */
    fun syncSleepClicked(askPermission: () -> Unit) {
        viewModelScope.launch {
            val context = getApplication<Application>()
            when (HealthConnectSleep.availability(context)) {
                HealthConnectSleep.Availability.UNSUPPORTED -> sleepMessage = "This phone does not have Health Connect, so sleep cannot be read."
                HealthConnectSleep.Availability.NEEDS_INSTALL_OR_UPDATE -> sleepMessage = "Install or update Health Connect from Google Play, then try again."
                HealthConnectSleep.Availability.READY -> if (runCatching { HealthConnectSleep.hasPermission(context) }.getOrDefault(false)) sync() else askPermission()
            }
        }
    }
    fun sleepPermissionDenied() { sleepMessage = "Sleep was not shared. Allow \"Sleep\" for HM Gym in Health Connect to send it to your computer." }

    // ---------- Wireless app updates ----------
    var pendingUpdate by mutableStateOf<PendingUpdate?>(null); private set
    var updateBusy by mutableStateOf(false); private set
    var updateMessage by mutableStateOf<String?>(null); private set

    // Pairing screen state
    var found by mutableStateOf<List<FoundComputer>>(emptyList()); private set
    var searching by mutableStateOf(false); private set
    var pairMessage by mutableStateOf<String?>(null); private set
    var pairBusy by mutableStateOf(false); private set

    val pending get() = history.count { !it.synced }
    val exercises: List<ExerciseDef> get() = (custom + ExerciseLibrary.all).distinctBy { it.name.lowercase() }

    // Always check in on launch, even with nothing to upload, so a pushed update is noticed promptly.
    init { if (pairing != null) sync() }

    /** The top-level tab (Training or Food) to return to when backing out of Pair/Detail/etc. */
    private var lastTop: Screen = Screen.Home
    fun go(to: Screen) {
        if (to == Screen.Home || to == Screen.FoodHome) lastTop = to
        screen = to
        if (to == Screen.Pair) { pairMessage = null; if (found.isEmpty()) discover() }
    }
    fun back() {
        val current = screen
        screen = when (current) {
            Screen.PickExercise -> editing?.let { Screen.EditWorkout(it.id) } ?: Screen.ActiveWorkout
            is Screen.EditWorkout -> { editing = null; Screen.Detail(current.id) }
            else -> lastTop
        }
    }

    // ---------- Workout ----------
    private val defaultNames = listOf("Morning workout", "Afternoon workout", "Evening workout")
    private fun defaultName(): String = when (LocalTime.now().hour) { in 4..11 -> defaultNames[0]; in 12..16 -> defaultNames[1]; else -> defaultNames[2] }

    /** Starts a workout, or opens the one in progress. With a [template], the same exercises and sets are laid out again, unticked. */
    fun startWorkout(template: Workout? = null) {
        if (active == null) {
            val exercises = template?.exercises?.map { e -> e.copy(sets = e.sets.map { it.copy(done = false, completedAt = null) }) } ?: emptyList()
            applyActive(Workout(UUID.randomUUID().toString(), template?.name?.takeIf { it !in defaultNames } ?: defaultName(), OffsetDateTime.now().withNano(0).toString(), exercises = exercises))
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

    fun discardWorkout() { applyActive(null); skipRest(); screen = Screen.Home }

    /** Keep only ticked sets; exercises with none are dropped. Returns false if nothing was ticked. */
    fun finishWorkout(): Boolean {
        val w = active ?: return false
        val exercises = w.exercises.map { e -> e.copy(sets = e.sets.filter { it.done }) }.filter { it.sets.isNotEmpty() }
        if (exercises.isEmpty()) return false
        val done = w.copy(exercises = exercises, endedAt = OffsetDateTime.now().withNano(0).toString(), name = w.name.ifBlank { defaultName() })
        saveHistory(listOf(done) + history)
        applyActive(null); skipRest()
        screen = Screen.Detail(done.id)
        sync()
        return true
    }
    fun deleteWorkout(id: String) {
        history.firstOrNull { it.id == id }?.let { rememberDeletion(Deletion("workout", it.id, it.startedAt)) }
        saveHistory(history.filterNot { it.id == id }); screen = Screen.Home
        if (pairing != null) sync()
    }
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
        RestTimer.schedule(getApplication(), restEndsAt!!)
        restJob?.cancel()
        restJob = viewModelScope.launch {
            while (true) {
                val end = restEndsAt ?: return@launch
                val left = end - System.currentTimeMillis()
                // The alarm does the same; whichever comes first wins. This one stops when the phone sleeps.
                if (left <= 0) { restEndsAt = null; RestTimer.finish(getApplication(), end); return@launch }
                delay(minOf(left, 500))
            }
        }
    }
    fun adjustRest(bySeconds: Int) {
        val end = restEndsAt ?: return
        restEndsAt = (end + bySeconds * 1000L).coerceAtLeast(System.currentTimeMillis() + 1000)
        restTotal = (restTotal + bySeconds).coerceAtLeast(5)
        RestTimer.schedule(getApplication(), restEndsAt!!)
    }
    fun skipRest() { restJob?.cancel(); restEndsAt = null; RestTimer.cancel(getApplication()) }
    fun setDefaultRest(seconds: Int) { restSeconds = seconds.coerceIn(15, 600); store.restSeconds = restSeconds }
    /** True the first time a rest starts on a phone that needs permission for notifications (Android 13 and later). */
    fun shouldAskForNotifications(): Boolean {
        if (Build.VERSION.SDK_INT < 33 || store.askedForNotifications || RestTimer.canNotify(getApplication())) return false
        store.askedForNotifications = true
        return true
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
                screen = lastTop
                sync()
            } catch (e: SyncException) { pairMessage = e.message }
            catch (e: Exception) { pairMessage = "Pairing failed: ${e.message}" }
            pairBusy = false
        }
    }
    fun unpair() { pairing = null; store.savePairing(null); syncMessage = null }

    /** Something changed during a sync, which had already collected what to send. */
    private var syncAgain = false
    private var lastSyncAt = 0L

    /** Coming back to the app. Not while a sync runs or has only just finished, such as on return from a permission question. */
    fun onResumed() {
        if (pairing != null && !syncing && System.currentTimeMillis() - lastSyncAt > 15_000) sync()
    }

    /** Send every workout, food/drink entry and deletion the computer does not have yet, and refresh the meal library. If the computer's address changed, find it again on the Wi-Fi. */
    fun sync() {
        var p = pairing ?: run { syncMessage = "Pair with Health Monitor to back up your workouts and food log."; return }
        if (syncing) { syncAgain = true; return }
        syncing = true
        viewModelScope.launch {
            var reached = false
            try {
                suspend fun <T> withReconnect(block: suspend (Pairing) -> T): T = try { block(p) } catch (e: SyncException) {
                    val moved = runCatching { SyncClient.discover() }.getOrDefault(emptyList()).firstOrNull { it.serverId == p.serverId && it.host != p.host } ?: throw e
                    p = p.copy(host = moved.host, port = moved.port); pairing = p; store.savePairing(p)
                    block(p)
                }
                var sent = 0; var failed = 0
                for (batch in history.filter { !it.synced }.chunked(MAX_WORKOUTS)) {
                    val results = withReconnect { SyncClient.upload(it, batch) }
                    saveHistory(workoutsAfterUpload(history, batch, results))
                    sent += results.size; failed += results.values.count { it != null }
                }
                for (batch in nutritionHistory.filter { !it.synced }.chunked(MAX_NUTRITION)) {
                    val results = withReconnect { SyncClient.uploadNutrition(it, batch) }
                    saveNutritionHistory(nutritionAfterUpload(nutritionHistory, results))
                    sent += results.size; failed += results.values.count { it != null }
                }
                // After the uploads, so something deleted while it was being sent is removed again.
                var computerTooOld = false
                for (batch in store.deletions().chunked(MAX_DELETIONS)) {
                    val results = withReconnect { SyncClient.delete(it, batch) }
                    if (results == null) { computerTooOld = true; break }
                    store.saveDeletions(store.deletions().filterNot { results.containsKey(it.id) && results[it.id] == null })
                }
                // Sleep goes along with every sync once it has been allowed. Nights are sent by their Health Connect id, so repeats are harmless.
                val context = getApplication<Application>()
                if (runCatching { HealthConnectSleep.hasPermission(context) }.getOrDefault(false)) {
                    try {
                        val nights = HealthConnectSleep.read(context)
                        if (nights.isEmpty()) sleepMessage = "No sleep found in Health Connect yet. Open Garmin Connect to sync your watch, then try again."
                        else {
                            val results = withReconnect { SyncClient.uploadSleep(it, nights) }
                            val failedSleep = results.values.count { r -> r != null }
                            val last = nights.last()
                            sleepMessage = if (failedSleep > 0) "$failedSleep of ${nights.size} nights were not accepted: ${results.values.firstOrNull { r -> r != null }}"
                            else "Sleep sent: ${nights.size} ${if (nights.size == 1) "night" else "nights"}, the latest ${last.asleepMinutes() / 60} h ${"%02d".format(last.asleepMinutes() % 60)} min asleep."
                        }
                    } catch (e: SyncException) { throw e
                    } catch (e: Exception) { sleepMessage = "Could not read sleep: ${e.message}" }
                }
                runCatching { withReconnect { SyncClient.fetchNutritionLibrary(it) } }.onSuccess { nutritionLibrary = it; store.saveNutritionLibrary(it) }
                val check = withReconnect { SyncClient.check(it) }
                pendingUpdate = check.update?.takeIf { isNewerApp(it, installedVersionCode(), store.installedUpdateSha) }
                syncMessage = when {
                    failed > 0 -> "$failed ${if (failed == 1) "item was" else "items were"} not accepted — open it to see why."
                    computerTooOld -> "Update Health Monitor on ${check.name} so that what you delete here is removed there too."
                    sent == 0 -> "Connected to ${check.name}."
                    else -> "Backed up $sent ${if (sent == 1) "item" else "items"} to ${p.serverName}."
                }
                reached = true
            } catch (e: SyncException) {
                syncMessage = e.message
                if (e.message?.contains("no longer paired") == true) unpair()
            } catch (e: Exception) { syncMessage = "Sync failed: ${e.message}" }
            finally {
                syncing = false; lastSyncAt = System.currentTimeMillis()
                val again = syncAgain; syncAgain = false
                if (again && reached) sync()
            }
        }
    }
    private fun installedVersionCode(): Long {
        val app = getApplication<Application>()
        return androidx.core.content.pm.PackageInfoCompat.getLongVersionCode(app.packageManager.getPackageInfo(app.packageName, 0))
    }
    /** Remembered until the computer has removed it too. Saved before the item itself goes, so closing the app in between loses nothing. */
    private fun rememberDeletion(deletion: Deletion) = store.saveDeletions(store.deletions().filterNot { it.id == deletion.id } + deletion)

    // ---------- Food & drink logging ----------
    private fun saveNutritionHistory(list: List<NutritionEntry>) { nutritionHistory = list; store.saveNutritionHistory(list) }
    private fun logEntry(name: String, category: NutritionCategory, volumeMl: Int?, quantity: String?, templateId: String?, calories: Int? = null) {
        val entry = NutritionEntry(UUID.randomUUID().toString(), name, category, OffsetDateTime.now().withNano(0).toString(), volumeMl, quantity, templateId, calories)
        saveNutritionHistory(listOf(entry) + nutritionHistory)
        sync()
    }
    /** What the last tap did, shown at the top of the Food screen so a tap never looks like it did nothing. */
    var foodMessage by mutableStateOf<String?>(null); private set
    fun logPreset(preset: NutritionPreset, serving: ServingOption) {
        // A serving with no volume (a food) is recorded by its label, e.g. "1 breast".
        logEntry(preset.name, preset.category, serving.volumeMl, if (serving.volumeMl == null) serving.label else null, preset.id, serving.calories)
        foodMessage = "Added ${preset.name}${serving.volumeMl?.let { " · $it ml" } ?: " · ${serving.label}"}"
    }
    fun logCustom(name: String, category: NutritionCategory, volumeMl: Int?, quantity: String?, calories: Int? = null) {
        if (name.isBlank()) return
        logEntry(name.trim().take(80), category, volumeMl, quantity?.trim()?.takeIf { it.isNotBlank() }, null, calories)
        foodMessage = "Added ${name.trim().take(80)}"
    }
    fun logMealTemplate(template: MealTemplate) {
        val now = OffsetDateTime.now().withNano(0).toString()
        val entries = template.items.map { NutritionEntry(UUID.randomUUID().toString(), it.name, NutritionCategory.FOOD, now, it.volumeMl, it.quantity, template.id, it.calories) }
        saveNutritionHistory(entries + nutritionHistory)
        foodMessage = "Added ${template.name}: ${template.items.joinToString(", ") { it.name }}"
        sync()
    }
    fun deleteNutritionEntry(id: String) {
        nutritionHistory.firstOrNull { it.id == id }?.let { rememberDeletion(Deletion("nutrition", it.id, it.loggedAt)) }
        saveNutritionHistory(nutritionHistory.filterNot { it.id == id })
        if (pairing != null) sync()
    }

    // ---------- Wireless app updates ----------
    /** Downloads the APK the computer pushed and hands it to the system installer. The install itself still needs the user's tap, per Android policy. */
    fun downloadAndInstallUpdate() {
        val p = pairing ?: return
        val update = pendingUpdate ?: return
        if (updateBusy) return
        updateBusy = true; updateMessage = null
        viewModelScope.launch {
            try {
                val app = getApplication<Application>()
                val dest = File(app.cacheDir, "update.apk")
                SyncClient.downloadUpdate(p, dest)
                // The offer stays until the new version is running: the installer can still be cancelled.
                if (update.versionCode <= 0) { store.installedUpdateSha = update.sha256; pendingUpdate = null }
                val uri = androidx.core.content.FileProvider.getUriForFile(app, "${app.packageName}.fileprovider", dest)
                val intent = android.content.Intent(android.content.Intent.ACTION_VIEW).apply {
                    setDataAndType(uri, "application/vnd.android.package-archive")
                    addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
                }
                app.startActivity(intent)
            } catch (e: SyncException) { updateMessage = e.message }
            catch (e: Exception) { updateMessage = "Could not download the update: ${e.message}" }
            finally { updateBusy = false }
        }
    }
    fun dismissUpdate() { pendingUpdate = null }
}
