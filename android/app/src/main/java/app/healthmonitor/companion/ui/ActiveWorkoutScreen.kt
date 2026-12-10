package app.healthmonitor.companion.ui

import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.IconButton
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
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ActiveWorkoutScreen(vm: AppViewModel) {
    val workout = vm.active ?: return
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(workout.startedAt) { while (true) { delay(1000); now = System.currentTimeMillis() } }
    var editingName by remember { mutableStateOf(false) }
    var confirmDiscard by remember { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text(formatDuration(workout.durationSeconds()), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.primary)
                        Text(workout.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, modifier = Modifier.clickableText { editingName = true })
                    }
                },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("Home") } },
                actions = {
                    TextButton(onClick = { confirmDiscard = true }) { Text("Discard") }
                    Button(onClick = { if (!vm.finishWorkout()) scope.launch { snackbar.showSnackbar("Log at least one set before finishing.") } }) { Text("Finish") }
                    Spacer(Modifier.width(8.dp))
                },
            )
        },
        snackbarHost = { SnackbarHost(snackbar) { Snackbar(it) } },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding)) {
            if (vm.restEndsAt != null) RestTimerBar(vm)
            LazyColumn(modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                itemsIndexed(workout.exercises) { index, exercise ->
                    ExerciseCard(
                        exercise = exercise,
                        onAddSet = { vm.addSet(index) },
                        onToggleDone = { set -> if (!vm.toggleDone(index, set)) scope.launch { snackbar.showSnackbar("Enter a weight or reps first.") } },
                        onUpdateSet = { set, value -> vm.updateSet(index, set, value) },
                        onRemoveSet = { set -> vm.removeSet(index, set) },
                        onRemove = { vm.removeExercise(index) },
                        onMoveUp = { vm.moveExercise(index, -1) },
                        onMoveDown = { vm.moveExercise(index, 1) },
                        canMoveUp = index > 0,
                        canMoveDown = index < workout.exercises.lastIndex,
                    )
                }
                item {
                    Button(onClick = { vm.go(Screen.PickExercise) }, modifier = Modifier.fillMaxWidth()) { Text("+ Add exercise") }
                }
                item { Spacer(Modifier.height(24.dp)) }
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
private fun RestTimerBar(vm: AppViewModel) {
    var tick by remember { mutableLongStateOf(0L) }
    LaunchedEffect(vm.restEndsAt) { while (vm.restEndsAt != null) { delay(250); tick++ } }
    val endsAt = vm.restEndsAt ?: return
    val remaining = ((endsAt - System.currentTimeMillis()) / 1000.0).let { if (it < 0) 0 else it }.toInt()
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text("Rest · ${formatDuration(remaining.toLong())}", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
        Row {
            TextButton(onClick = { vm.adjustRest(-15) }) { Text("−15s") }
            TextButton(onClick = { vm.adjustRest(15) }) { Text("+15s") }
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
) {
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(exercise.name, style = MaterialTheme.typography.titleMedium)
                    exercise.muscle?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                }
                Row {
                    TextButton(onClick = onMoveUp, enabled = canMoveUp) { Text("↑") }
                    TextButton(onClick = onMoveDown, enabled = canMoveDown) { Text("↓") }
                    TextButton(onClick = onRemove) { Text("Remove") }
                }
            }
            Spacer(Modifier.height(8.dp))
            exercise.sets.forEachIndexed { setIndex, set ->
                SetRow(
                    index = setIndex,
                    set = set,
                    tracking = exercise.tracking,
                    onToggleDone = { onToggleDone(setIndex) },
                    onUpdate = { onUpdateSet(setIndex, it) },
                    onRemove = { onRemoveSet(setIndex) },
                    showDoneCheckbox = showDoneCheckbox,
                )
            }
            TextButton(onClick = onAddSet) { Text("+ Add set") }
        }
    }
}

@Composable
fun SetRow(index: Int, set: LoggedSet, tracking: Tracking, onToggleDone: () -> Unit, onUpdate: (LoggedSet) -> Unit, onRemove: () -> Unit, showDoneCheckbox: Boolean = true) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        KindChip(set.kind, onCycle = { onUpdate(set.copy(kind = nextKind(set.kind))) })
        Text("${index + 1}", style = MaterialTheme.typography.bodySmall, modifier = Modifier.width(18.dp))
        if (tracking != Tracking.DURATION) {
            if (tracking == Tracking.WEIGHT_REPS) {
                NumberField(set.weightKg?.let { formatNumber(it) } ?: "", "kg", Modifier.weight(1f)) { onUpdate(set.copy(weightKg = it.toDoubleOrNull())) }
            }
            NumberField(set.reps?.toString() ?: "", "reps", Modifier.weight(1f)) { onUpdate(set.copy(reps = it.toIntOrNull())) }
        } else {
            NumberField(set.durationSeconds?.toString() ?: "", "sec", Modifier.weight(1f)) { onUpdate(set.copy(durationSeconds = it.toIntOrNull())) }
        }
        if (showDoneCheckbox) Checkbox(checked = set.done, onCheckedChange = { onToggleDone() })
        IconButton(onClick = onRemove) { Text("✕") }
    }
}

@Composable
fun KindChip(kind: SetKind, onCycle: () -> Unit) {
    val label = if (kind == SetKind.NORMAL) "·" else kind.badge
    TextButton(onClick = onCycle, modifier = Modifier.width(44.dp)) { Text(label, fontWeight = FontWeight.Bold) }
}

@Composable
fun NumberField(value: String, suffix: String, modifier: Modifier, onChange: (String) -> Unit) {
    OutlinedTextField(
        value = value,
        onValueChange = onChange,
        modifier = modifier,
        singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
        suffix = { Text(suffix, style = MaterialTheme.typography.labelSmall) },
    )
}

fun nextKind(kind: SetKind): SetKind = when (kind) {
    SetKind.NORMAL -> SetKind.WARMUP
    SetKind.WARMUP -> SetKind.DROP
    SetKind.DROP -> SetKind.FAILURE
    SetKind.FAILURE -> SetKind.NORMAL
}

fun formatNumber(value: Double): String = if (value % 1.0 == 0.0) value.toLong().toString() else value.toString()

fun Modifier.clickableText(onClick: () -> Unit): Modifier = this.clickable(onClick = onClick)
