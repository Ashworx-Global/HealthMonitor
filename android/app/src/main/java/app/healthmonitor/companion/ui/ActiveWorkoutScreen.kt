package app.healthmonitor.companion.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.sp
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.clickable
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.ui.focus.FocusDirection
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import app.healthmonitor.companion.model.formatVolume
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.model.LoggedExercise
import app.healthmonitor.companion.model.LoggedSet
import app.healthmonitor.companion.model.SetKind
import app.healthmonitor.companion.model.Tracking
import app.healthmonitor.companion.model.formatDuration
import app.healthmonitor.companion.rest.RestTimer
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ActiveWorkoutScreen(vm: AppViewModel) {
    val workout = vm.active ?: return
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(workout.startedAt) { while (true) { delay(1000); now = System.currentTimeMillis() } }
    var editingName by remember { mutableStateOf(false) }
    var editingRest by remember { mutableStateOf(false) }
    val context = LocalContext.current
    val askForNotifications = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }
    LaunchedEffect(vm.restEndsAt != null) {
        if (vm.restEndsAt != null && vm.shouldAskForNotifications()) askForNotifications.launch("android.permission.POST_NOTIFICATIONS")
    }
    var confirmDiscard by remember { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()
    val elapsed = workout.durationSeconds(OffsetDateTime.ofInstant(Instant.ofEpochMilli(now), ZoneId.systemDefault()))

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Text(workout.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, maxLines = 1, modifier = Modifier.clickableText { editingName = true })
                },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("‹ Home") } },
                actions = {
                    Button(onClick = { if (!vm.finishWorkout()) scope.launch { snackbar.showSnackbar("Tick at least one set before finishing.") } }) { Text("Finish") }
                    Spacer(Modifier.width(12.dp))
                },
            )
        },
        snackbarHost = { SnackbarHost(snackbar) { Snackbar(it) } },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding).imePadding()) {
            if (vm.restEndsAt != null) RestTimerBar(vm)
            LazyColumn(modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 12.dp, end = 12.dp, top = 4.dp, bottom = 32.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                item {
                    Row(Modifier.fillMaxWidth().padding(vertical = 8.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                        Stat("Duration", formatDuration(elapsed))
                        Stat("Volume", formatVolume(workout.volumeKg))
                        Stat("Sets", workout.workingSets.toString())
                    }
                    TextButton(onClick = { editingRest = true }) { Text("Rest between sets: ${formatDuration(vm.restSeconds.toLong())}") }
                }
                itemsIndexed(workout.exercises) { index, exercise ->
                    ExerciseCard(
                        exercise = exercise,
                        onAddSet = { vm.addSet(index) },
                        onToggleDone = { set -> if (!vm.toggleDone(index, set)) scope.launch { snackbar.showSnackbar("Enter the reps first.") } },
                        onUpdateSet = { set, value -> vm.updateSet(index, set, value) },
                        onRemoveSet = { set -> vm.removeSet(index, set) },
                        onRemove = { vm.removeExercise(index) },
                        onMoveUp = { vm.moveExercise(index, -1) },
                        onMoveDown = { vm.moveExercise(index, 1) },
                        canMoveUp = index > 0,
                        canMoveDown = index < workout.exercises.lastIndex,
                        previous = vm.previousSets(exercise.name),
                    )
                }
                item { FilledTonalButton(onClick = { vm.go(Screen.PickExercise) }, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("+ Add exercise") } }
                item { TextButton(onClick = { confirmDiscard = true }, modifier = Modifier.fillMaxWidth()) { Text("Discard workout", color = MaterialTheme.colorScheme.error) } }
            }
        }
    }

    if (editingName) {
        var text by remember(workout.name) { mutableStateOf(workout.name) }
        AlertDialog(
            onDismissRequest = { editingName = false },
            title = { Text("Workout name") },
            text = { OutlinedTextField(value = text, onValueChange = { text = it }, singleLine = true) },
            confirmButton = { TextButton(onClick = { vm.rename(text); editingName = false }) { Text("Save") } },
            dismissButton = { TextButton(onClick = { editingName = false }) { Text("Cancel") } },
        )
    }
    if (editingRest) {
        AlertDialog(
            onDismissRequest = { editingRest = false },
            title = { Text("Rest between sets") },
            text = {
                Column {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        TextButton(onClick = { vm.setDefaultRest(vm.restSeconds - 15) }, enabled = vm.restSeconds > 15) { Text("−15 s") }
                        Text(formatDuration(vm.restSeconds.toLong()), style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.Bold)
                        TextButton(onClick = { vm.setDefaultRest(vm.restSeconds + 15) }, enabled = vm.restSeconds < 600) { Text("+15 s") }
                    }
                    Text("Used from the next set you tick.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    if (!RestTimer.canNotify(context)) {
                        Spacer(Modifier.height(8.dp))
                        Text("Notifications are off, so you will not be told that a rest is over unless this app is open.", style = MaterialTheme.typography.bodySmall)
                        TextButton(onClick = { RestTimer.openNotificationSettings(context) }) { Text("Notification settings") }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { editingRest = false }) { Text("Done") } },
        )
    }
    if (confirmDiscard) {
        AlertDialog(
            onDismissRequest = { confirmDiscard = false },
            title = { Text("Discard this workout?") },
            text = { Text("Everything logged so far will be lost.") },
            confirmButton = { TextButton(onClick = { vm.discardWorkout(); confirmDiscard = false }) { Text("Discard") } },
            dismissButton = { TextButton(onClick = { confirmDiscard = false }) { Text("Keep going") } },
        )
    }
}

@Composable
private fun Stat(label: String, value: String) {
    Column {
        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
    }
}

@Composable
private fun RestTimerBar(vm: AppViewModel) {
    var tick by remember { mutableLongStateOf(0L) }
    LaunchedEffect(vm.restEndsAt) { while (vm.restEndsAt != null) { delay(250); tick++ } }
    val endsAt = vm.restEndsAt ?: return
    val remaining = ((endsAt - System.currentTimeMillis()) / 1000.0).let { if (it < 0) 0 else it }.toInt()
    Row(
        Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.primaryContainer).padding(horizontal = 16.dp, vertical = 4.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text("Rest ${formatDuration(remaining.toLong())}", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onPrimaryContainer, fontWeight = FontWeight.Bold)
        Row {
            TextButton(onClick = { vm.adjustRest(-15) }) { Text("−15") }
            TextButton(onClick = { vm.adjustRest(15) }) { Text("+15") }
            TextButton(onClick = { vm.skipRest() }) { Text("Skip") }
        }
    }
}

@Composable
fun ExerciseCard(
    exercise: LoggedExercise,
    onAddSet: () -> Unit,
    onToggleDone: (Int) -> Unit,
    onUpdateSet: (Int, LoggedSet) -> Unit,
    onRemoveSet: (Int) -> Unit,
    onRemove: () -> Unit,
    onMoveUp: () -> Unit,
    onMoveDown: () -> Unit,
    canMoveUp: Boolean,
    canMoveDown: Boolean,
    showDoneCheckbox: Boolean = true,
    previous: List<LoggedSet> = emptyList(),
) {
    var menu by remember { mutableStateOf(false) }
    val t = exercise.tracking
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 10.dp, vertical = 12.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f).padding(start = 4.dp)) {
                    Text(exercise.name, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
                    exercise.muscle?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                }
                Box {
                    TextButton(onClick = { menu = true }) { Text("⋯", style = MaterialTheme.typography.titleLarge) }
                    DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                        if (canMoveUp) DropdownMenuItem(text = { Text("Move up") }, onClick = { menu = false; onMoveUp() })
                        if (canMoveDown) DropdownMenuItem(text = { Text("Move down") }, onClick = { menu = false; onMoveDown() })
                        DropdownMenuItem(text = { Text("Remove exercise", color = MaterialTheme.colorScheme.error) }, onClick = { menu = false; onRemove() })
                    }
                }
            }
            Spacer(Modifier.height(6.dp))
            // Column headers: widths match the set rows below.
            Row(Modifier.fillMaxWidth().padding(bottom = 4.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                HeaderCell("SET", Modifier.width(40.dp))
                HeaderCell("PREVIOUS", Modifier.weight(1.3f))
                if (t == Tracking.WEIGHT_REPS) HeaderCell("KG", Modifier.weight(1f))
                HeaderCell(if (t == Tracking.DURATION) "SEC" else "REPS", Modifier.weight(1f))
                if (showDoneCheckbox) HeaderCell("✓", Modifier.width(44.dp))
            }
            exercise.sets.forEachIndexed { setIndex, set ->
                SetRow(
                    index = setIndex,
                    set = set,
                    tracking = t,
                    previous = previous.getOrNull(setIndex),
                    onToggleDone = { onToggleDone(setIndex) },
                    onUpdate = { onUpdateSet(setIndex, it) },
                    onRemove = { onRemoveSet(setIndex) },
                    showDoneCheckbox = showDoneCheckbox,
                )
            }
            Spacer(Modifier.height(4.dp))
            FilledTonalButton(onClick = onAddSet, modifier = Modifier.fillMaxWidth().heightIn(min = 44.dp)) { Text("+ Add set") }
        }
    }
}

@Composable
private fun HeaderCell(text: String, modifier: Modifier) {
    Text(text, modifier = modifier, textAlign = TextAlign.Center, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
}

private fun previousLabel(p: LoggedSet?, t: Tracking): String = when {
    p == null -> "—"
    t == Tracking.DURATION -> p.durationSeconds?.let { "$it s" } ?: "—"
    t == Tracking.REPS -> p.reps?.let { "$it reps" } ?: "—"
    else -> if (p.weightKg != null && p.reps != null) "${formatNumber(p.weightKg)} × ${p.reps}" else "—"
}

@Composable
fun SetRow(index: Int, set: LoggedSet, tracking: Tracking, onToggleDone: () -> Unit, onUpdate: (LoggedSet) -> Unit, onRemove: () -> Unit, showDoneCheckbox: Boolean = true, previous: LoggedSet? = null) {
    var menu by remember { mutableStateOf(false) }
    val done = showDoneCheckbox && set.done
    val scheme = MaterialTheme.colorScheme
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).background(if (done) scheme.primaryContainer.copy(alpha = 0.55f) else Color.Transparent).padding(vertical = 3.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        // SET: number (or W/D/F); tap to change the kind of set or delete it.
        Box(Modifier.width(40.dp), contentAlignment = Alignment.Center) {
            Box(
                Modifier.size(38.dp).clip(RoundedCornerShape(8.dp)).background(scheme.surfaceContainerLowest).border(1.dp, scheme.outline, RoundedCornerShape(8.dp)).clickable { menu = true },
                contentAlignment = Alignment.Center,
            ) {
                Text(if (set.kind == SetKind.NORMAL) "${index + 1}" else set.kind.badge, fontWeight = FontWeight.Bold, color = if (set.kind == SetKind.NORMAL) scheme.onSurface else scheme.secondary)
            }
            DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                SetKind.entries.forEach { kind -> DropdownMenuItem(text = { Text(kind.label) }, onClick = { menu = false; onUpdate(set.copy(kind = kind)) }) }
                HorizontalDivider()
                DropdownMenuItem(text = { Text("Delete set", color = scheme.error) }, onClick = { menu = false; onRemove() })
            }
        }
        // PREVIOUS: what you did last time; tap to copy it into this set.
        Text(
            previousLabel(previous, tracking),
            modifier = Modifier.weight(1.3f).clip(RoundedCornerShape(6.dp)).clickable(enabled = previous != null && !set.done) {
                previous?.let { onUpdate(set.copy(weightKg = it.weightKg ?: set.weightKg, reps = it.reps ?: set.reps, durationSeconds = it.durationSeconds ?: set.durationSeconds)) }
            }.padding(vertical = 10.dp),
            textAlign = TextAlign.Center, maxLines = 1, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant,
        )
        when (tracking) {
            Tracking.WEIGHT_REPS -> {
                NumberBox(set.weightKg, previous?.weightKg, decimal = true, done = done, modifier = Modifier.weight(1f), imeAction = ImeAction.Next) { onUpdate(set.copy(weightKg = it)) }
                NumberBox(set.reps?.toDouble(), previous?.reps?.toDouble(), decimal = false, done = done, modifier = Modifier.weight(1f), imeAction = ImeAction.Done) { onUpdate(set.copy(reps = it?.toInt())) }
            }
            Tracking.REPS -> NumberBox(set.reps?.toDouble(), previous?.reps?.toDouble(), decimal = false, done = done, modifier = Modifier.weight(1f), imeAction = ImeAction.Done) { onUpdate(set.copy(reps = it?.toInt())) }
            Tracking.DURATION -> NumberBox(set.durationSeconds?.toDouble(), previous?.durationSeconds?.toDouble(), decimal = false, done = done, modifier = Modifier.weight(1f), imeAction = ImeAction.Done) { onUpdate(set.copy(durationSeconds = it?.toInt())) }
        }
        if (showDoneCheckbox) {
            Box(
                Modifier.width(44.dp).height(44.dp).clip(RoundedCornerShape(8.dp)).background(if (set.done) scheme.primary else scheme.surfaceContainerLowest).border(1.dp, if (set.done) scheme.primary else scheme.outline, RoundedCornerShape(8.dp)).clickable { onToggleDone() },
                contentAlignment = Alignment.Center,
            ) { Text("✓", fontWeight = FontWeight.Bold, fontSize = 18.sp, color = if (set.done) scheme.onPrimary else scheme.onSurfaceVariant) }
        }
    }
}

/**
 * A compact number box. It keeps its own text while you type, so "2." and "10" survive; the last value you used is
 * shown faintly as a hint and is filled in when you tick the set without typing.
 */
@Composable
fun NumberBox(value: Double?, hint: Double?, decimal: Boolean, done: Boolean, modifier: Modifier, imeAction: ImeAction, onChange: (Double?) -> Unit) {
    var text by remember { mutableStateOf(value?.let { formatNumber(it) } ?: "") }
    fun parse(t: String): Double? = if (decimal) t.toDoubleOrNull() else t.toIntOrNull()?.toDouble()
    LaunchedEffect(value) { if (parse(text) != value) text = value?.let { formatNumber(it) } ?: "" }
    val scheme = MaterialTheme.colorScheme
    val focus = LocalFocusManager.current
    BasicTextField(
        value = text,
        onValueChange = { raw ->
            val cleaned = if (decimal) raw.replace(',', '.').filterIndexed { i, c -> c.isDigit() || (c == '.' && raw.replace(',', '.').indexOf('.') == i) } else raw.filter(Char::isDigit)
            if (cleaned.length <= if (decimal) 7 else 4) { text = cleaned; onChange(parse(cleaned)) }
        },
        modifier = modifier,
        singleLine = true,
        textStyle = TextStyle(color = scheme.onSurface, fontSize = 17.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center),
        cursorBrush = SolidColor(scheme.primary),
        keyboardOptions = KeyboardOptions(keyboardType = if (decimal) KeyboardType.Decimal else KeyboardType.Number, imeAction = imeAction),
        keyboardActions = KeyboardActions(onNext = { focus.moveFocus(FocusDirection.Next) }, onDone = { focus.clearFocus() }),
        decorationBox = { inner ->
            Box(
                Modifier.fillMaxWidth().height(44.dp).clip(RoundedCornerShape(8.dp)).background(if (done) Color.Transparent else scheme.surfaceContainerLowest).border(1.dp, if (done) Color.Transparent else scheme.outline, RoundedCornerShape(8.dp)).padding(horizontal = 4.dp),
                contentAlignment = Alignment.Center,
            ) {
                if (text.isEmpty() && hint != null) Text(formatNumber(hint), fontSize = 17.sp, color = scheme.onSurfaceVariant.copy(alpha = 0.45f), textAlign = TextAlign.Center)
                inner()
            }
        },
    )
}

fun formatNumber(value: Double): String = if (value % 1.0 == 0.0) value.toLong().toString() else value.toString()

fun Modifier.clickableText(onClick: () -> Unit): Modifier = this.clickable(onClick = onClick)
