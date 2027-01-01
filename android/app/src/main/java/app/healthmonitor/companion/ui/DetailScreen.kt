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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.model.LoggedExercise
import app.healthmonitor.companion.model.LoggedSet
import app.healthmonitor.companion.model.SetKind
import app.healthmonitor.companion.model.Tracking
import app.healthmonitor.companion.model.formatDuration
import app.healthmonitor.companion.model.formatKg
import app.healthmonitor.companion.model.formatVolume
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter

private val dateFormat = DateTimeFormatter.ofPattern("EEEE d MMMM yyyy · HH:mm")

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DetailScreen(vm: AppViewModel, id: String) {
    val workout = vm.history.firstOrNull { it.id == id }
    var confirmDelete by remember { mutableStateOf(false) }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text(workout?.name ?: "Workout") },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("Back") } },
                actions = {
                    if (workout != null) {
                        TextButton(onClick = { vm.startEditingWorkout(id) }) { Text("Edit") }
                        TextButton(onClick = { confirmDelete = true }) { Text("Delete") }
                    }
                },
            )
        },
    ) { padding ->
        if (workout == null) {
            Column(Modifier.fillMaxSize().padding(padding).padding(16.dp)) { Text("This workout was removed.") }
            return@Scaffold
        }
        LazyColumn(modifier = Modifier.fillMaxSize().padding(padding), contentPadding = PaddingValues(16.dp)) {
            item {
                Text(
                    runCatching { OffsetDateTime.parse(workout.startedAt).format(dateFormat) }.getOrDefault(workout.startedAt),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Spacer(Modifier.height(4.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    Stat("Duration", formatDuration(workout.durationSeconds()))
                    Stat("Sets", workout.workingSets.toString())
                    Stat("Volume", formatVolume(workout.volumeKg))
                }
                if (!workout.synced) {
                    Spacer(Modifier.height(8.dp))
                    Text(
                        workout.syncError ?: "Not backed up to Health Monitor yet.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                Spacer(Modifier.height(12.dp))
                FilledTonalButton(onClick = { vm.startWorkout(workout) }, enabled = vm.active == null, modifier = Modifier.fillMaxWidth()) {
                    Text(if (vm.active == null) "Repeat this workout" else "Finish your current workout to repeat this one")
                }
                Spacer(Modifier.height(16.dp))
            }
            items(workout.exercises) { exercise -> ExerciseSummary(exercise) }
        }
    }

    if (confirmDelete) {
        AlertDialog(
            onDismissRequest = { confirmDelete = false },
            title = { Text("Delete this workout?") },
            text = { Text("It is removed from your computer too. This cannot be undone.") },
            confirmButton = { TextButton(onClick = { vm.deleteWorkout(id); confirmDelete = false }) { Text("Delete") } },
            dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Cancel") } },
        )
    }
}

@Composable
private fun Stat(label: String, value: String) {
    Column {
        Text(value, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun ExerciseSummary(exercise: LoggedExercise) {
    Card(Modifier.fillMaxWidth().padding(bottom = 12.dp)) {
        Column(Modifier.padding(16.dp)) {
            Text(exercise.name, style = MaterialTheme.typography.titleMedium)
            exercise.muscle?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            Spacer(Modifier.height(8.dp))
            exercise.sets.forEachIndexed { index, set -> Text("${index + 1}. ${describeSet(set, exercise.tracking)}", style = MaterialTheme.typography.bodyMedium) }
        }
    }
}

private fun describeSet(set: LoggedSet, tracking: Tracking): String {
    val amount = when (tracking) {
        Tracking.WEIGHT_REPS -> if (set.weightKg != null) "${formatKg(set.weightKg)} kg × ${set.reps ?: 0}" else "bodyweight × ${set.reps ?: 0}"
        Tracking.REPS -> "${set.reps ?: 0} reps"
        Tracking.DURATION -> "${set.durationSeconds ?: 0} s"
    }
    return if (set.kind == SetKind.NORMAL) amount else "$amount (${set.kind.label})"
}
