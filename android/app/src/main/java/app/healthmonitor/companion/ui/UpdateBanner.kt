package app.healthmonitor.companion.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Card
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

/** Shown on Training and Food when the computer has pushed a build over Wi-Fi this phone hasn't installed yet. */
@Composable
fun UpdateBanner(vm: AppViewModel) {
    val update = vm.pendingUpdate ?: return
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp)) {
            Text("App update ready", style = MaterialTheme.typography.titleSmall)
            Text(
                "${(update.size / 1024.0 / 1024.0).let { "%.1f".format(it) }} MB · pushed from Health Monitor",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            vm.updateMessage?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error) }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End, verticalAlignment = Alignment.CenterVertically) {
                TextButton(onClick = { vm.dismissUpdate() }, enabled = !vm.updateBusy) { Text("Later") }
                TextButton(onClick = { vm.downloadAndInstallUpdate() }, enabled = !vm.updateBusy) { Text(if (vm.updateBusy) "Downloading…" else "Download & install") }
            }
        }
    }
}
