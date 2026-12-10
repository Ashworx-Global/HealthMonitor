package app.healthmonitor.companion.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.data.ExerciseDef
import app.healthmonitor.companion.model.Tracking

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PickExerciseScreen(vm: AppViewModel) {
    var query by remember { mutableStateOf("") }
    var customTracking by remember { mutableStateOf(Tracking.WEIGHT_REPS) }
    val matches = remember(query, vm.custom) { vm.exercises.filter { it.name.contains(query, ignoreCase = true) || it.muscle.contains(query, ignoreCase = true) } }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Add exercise") },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("Back") } },
            )
        },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding)) {
            OutlinedTextField(
                value = query,
                onValueChange = { query = it },
                modifier = Modifier.fillMaxWidth().padding(16.dp),
                singleLine = true,
                placeholder = { Text("Search exercises") },
            )
            LazyColumn(modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(matches, key = { it.name }) { def ->
                    Card(onClick = { vm.addExercise(def) }, modifier = Modifier.fillMaxWidth()) {
                        Row(Modifier.padding(16.dp).fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(def.name, style = MaterialTheme.typography.bodyLarge)
                            Text(def.muscle, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
                if (query.isNotBlank() && matches.none { it.name.equals(query, ignoreCase = true) }) {
                    item {
                        Card(modifier = Modifier.fillMaxWidth()) {
                            Column(Modifier.padding(16.dp)) {
                                Text("Add \"$query\" as a new exercise", style = MaterialTheme.typography.titleSmall)
                                SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 8.dp)) {
                                    val options = listOf("Weight × reps" to Tracking.WEIGHT_REPS, "Reps" to Tracking.REPS, "Time" to Tracking.DURATION)
                                    options.forEachIndexed { index, (label, tracking) ->
                                        SegmentedButton(
                                            selected = customTracking == tracking,
                                            onClick = { customTracking = tracking },
                                            shape = SegmentedButtonDefaults.itemShape(index = index, count = options.size),
                                        ) { Text(label, style = MaterialTheme.typography.labelSmall) }
                                    }
                                }
                                TextButton(onClick = { vm.addCustomExercise(ExerciseDef(query.trim(), "Other", customTracking)) }) { Text("Add exercise") }
                            }
                        }
                    }
                }
            }
        }
    }
}
