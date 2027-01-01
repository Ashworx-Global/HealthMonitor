package app.healthmonitor.companion.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.material3.Card
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.health.connect.client.PermissionController
import app.healthmonitor.companion.sync.HealthConnectSleep
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.model.Workout
import app.healthmonitor.companion.model.formatDuration
import app.healthmonitor.companion.model.formatVolume
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter

private val dateFormat = DateTimeFormatter.ofPattern("EEE d MMM · HH:mm")

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(vm: AppViewModel) {
    val askForSleep = rememberLauncherForActivityResult(PermissionController.createRequestPermissionResultContract()) { granted ->
        if (granted.containsAll(HealthConnectSleep.permissions)) vm.sync() else vm.sleepPermissionDenied()
    }
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("HM Gym", fontWeight = FontWeight.Bold) },
                actions = { TextButton(onClick = { vm.go(Screen.Pair) }) { Text(vm.pairing?.serverName ?: "Pair with computer") } },
            )
        },
        floatingActionButton = {
            if (vm.active == null) ExtendedFloatingActionButton(onClick = { vm.startWorkout() }) { Text("Start workout") }
        },
        bottomBar = { BottomNav(Screen.Home) { vm.go(it) } },
    ) { padding ->
        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(padding),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (vm.pendingUpdate != null) item { UpdateBanner(vm) }
            vm.active?.let { active ->
                item {
                    Card(onClick = { vm.go(Screen.ActiveWorkout) }, modifier = Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(16.dp)) {
                            Text("WORKOUT IN PROGRESS", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary)
                            Text(active.name, style = MaterialTheme.typography.titleLarge)
                            Text("${active.exercises.size} exercises · tap to resume", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
            if (vm.pairing != null) {
                item {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Column {
                            Text(vm.syncMessage ?: "Paired with ${vm.pairing?.serverName}.", style = MaterialTheme.typography.bodySmall)
                            if (vm.pending > 0) Text("${vm.pending} not backed up yet", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
                        }
                        TextButton(onClick = { vm.sync() }, enabled = !vm.syncing) { Text(if (vm.syncing) "Syncing…" else "Sync now") }
                    }
                }
                item {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Text(vm.sleepMessage ?: "Sleep from your Garmin watch comes through Health Connect.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
                        TextButton(onClick = { vm.syncSleepClicked { askForSleep.launch(HealthConnectSleep.permissions) } }, enabled = !vm.syncing) { Text("Sync sleep") }
                    }
                }
            } else if (vm.syncMessage != null) {
                item { Text(vm.syncMessage ?: "", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
            if (vm.history.isEmpty()) {
                item {
                    Box(Modifier.fillMaxWidth().padding(top = 48.dp), contentAlignment = Alignment.Center) {
                        Text("No workouts yet. Start one to begin logging.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
            items(vm.history, key = { it.id }) { workout -> HistoryRow(workout) { vm.go(Screen.Detail(workout.id)) } }
            item { Spacer(Modifier.height(72.dp)) }
        }
    }
}

@Composable
private fun HistoryRow(workout: Workout, onClick: () -> Unit) {
    Card(onClick = onClick, modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.padding(16.dp).fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Column {
                Text(workout.name, style = MaterialTheme.typography.titleMedium)
                Text(
                    runCatching { OffsetDateTime.parse(workout.startedAt).format(dateFormat) }.getOrDefault(workout.startedAt),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text("${workout.workingSets} sets · ${formatVolume(workout.volumeKg)}", style = MaterialTheme.typography.bodySmall)
            }
            Column(horizontalAlignment = Alignment.End) {
                Text(formatDuration(workout.durationSeconds()), style = MaterialTheme.typography.bodyMedium)
                if (!workout.synced) {
                    Text(
                        if (workout.syncError != null) "Sync failed" else "Not synced",
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
            }
        }
    }
}
