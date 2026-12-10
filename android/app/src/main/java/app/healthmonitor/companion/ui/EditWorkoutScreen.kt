package app.healthmonitor.companion.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch

/** Corrects a finished workout — e.g. a set logged wrong because of an app glitch. Changes are re-sent on save. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun EditWorkoutScreen(vm: AppViewModel) {
    val workout = vm.editing ?: return
    var editingName by remember { mutableStateOf(false) }
    val snackbar = remember { SnackbarHostState() }
    val scope = rememberCoroutineScope()

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("Editing", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.primary)
                        Text(workout.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, modifier = Modifier.clickableText { editingName = true })
                    }
                },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("Cancel") } },
                actions = {
                    Button(onClick = { if (!vm.saveEditing()) scope.launch { snackbar.showSnackbar("Log at least one set before saving.") } }) { Text("Save") }
                    Spacer(Modifier.width(8.dp))
                },
            )
        },
        snackbarHost = { SnackbarHost(snackbar) { Snackbar(it) } },
    ) { padding ->
        LazyColumn(modifier = Modifier.fillMaxSize().padding(padding), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            itemsIndexed(workout.exercises) { index, exercise ->
                ExerciseCard(
                    exercise = exercise,
                    onAddSet = { vm.addSetEditing(index) },
                    onToggleDone = {},
                    onUpdateSet = { set, value -> vm.updateSetEditing(index, set, value) },
                    onRemoveSet = { set -> vm.removeSetEditing(index, set) },
                    onRemove = { vm.removeExerciseEditing(index) },
                    onMoveUp = { vm.moveExerciseEditing(index, -1) },
                    onMoveDown = { vm.moveExerciseEditing(index, 1) },
                    canMoveUp = index > 0,
                    canMoveDown = index < workout.exercises.lastIndex,
                    showDoneCheckbox = false,
                )
            }
            item {
                Button(onClick = { vm.go(Screen.PickExercise) }, modifier = Modifier.fillMaxWidth()) { Text("+ Add exercise") }
            }
            item { Spacer(Modifier.height(24.dp)) }
        }
    }

    if (editingName) {
        var text by remember(workout.name) { mutableStateOf(workout.name) }
        AlertDialog(
            onDismissRequest = { editingName = false },
            title = { Text("Workout name") },
            text = { OutlinedTextField(value = text, onValueChange = { text = it }, singleLine = true) },
            confirmButton = { TextButton(onClick = { vm.renameEditing(text); editingName = false }) { Text("Save") } },
            dismissButton = { TextButton(onClick = { editingName = false }) { Text("Cancel") } },
        )
    }
}
