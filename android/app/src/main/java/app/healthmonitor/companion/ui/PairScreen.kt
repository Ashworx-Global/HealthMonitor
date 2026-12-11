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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.sync.COMPANION_PORT
import app.healthmonitor.companion.sync.FoundComputer

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PairScreen(vm: AppViewModel) {
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Pair with a computer") },
                navigationIcon = { TextButton(onClick = { vm.back() }) { Text("Back") } },
            )
        },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding).padding(16.dp)) {
            val paired = vm.pairing
            if (paired != null) {
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(16.dp)) {
                        Text("Paired", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary)
                        Text(paired.serverName, style = MaterialTheme.typography.titleLarge)
                        Spacer(Modifier.height(12.dp))
                        TextButton(onClick = { vm.unpair() }) { Text("Unpair this phone") }
                    }
                }
            } else {
                var selected by remember { mutableStateOf<FoundComputer?>(null) }
                var code by remember { mutableStateOf("") }

                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    Text("Computers on this Wi-Fi", style = MaterialTheme.typography.titleMedium)
                    TextButton(onClick = { vm.discover() }, enabled = !vm.searching) { Text(if (vm.searching) "Searching…" else "Search again") }
                }
                Text(
                    "Open Health Monitor on your computer, go to Settings → Phone companion, and press \"Pair a phone\" to get a code.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Spacer(Modifier.height(12.dp))
                if (vm.searching && vm.found.isEmpty()) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        CircularProgressIndicator(Modifier.height(20.dp))
                        Spacer(Modifier.height(8.dp))
                        Text("Looking for computers…", style = MaterialTheme.typography.bodySmall)
                    }
                }
                LazyColumn(Modifier.fillMaxWidth(), contentPadding = PaddingValues(vertical = 8.dp)) {
                    items(vm.found, key = { it.serverId }) { computer ->
                        Card(onClick = { selected = computer; code = "" }, modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp)) {
                            Text(computer.name, modifier = Modifier.padding(16.dp), fontWeight = if (selected?.serverId == computer.serverId) FontWeight.Bold else FontWeight.Normal)
                        }
                    }
                }
                selected?.let { computer ->
                    Spacer(Modifier.height(12.dp))
                    Text("Enter the 6-digit code shown on ${computer.name}", style = MaterialTheme.typography.bodyMedium)
                    OutlinedTextField(
                        value = code,
                        onValueChange = { if (it.length <= 6) code = it.filter(Char::isDigit) },
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
                        placeholder = { Text("000000") },
                    )
                    Button(
                        onClick = { vm.pair(computer.host, computer.port, code) },
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
                        enabled = code.length == 6 && !vm.pairBusy,
                    ) { Text(if (vm.pairBusy) "Pairing…" else "Pair") }
                }
                if (selected == null) {
                    Spacer(Modifier.height(16.dp))
                    var manualHost by remember { mutableStateOf("") }
                    var manualCode by remember { mutableStateOf("") }
                    Text("Not showing up? Enter it directly", style = MaterialTheme.typography.titleMedium)
                    Text(
                        "Read the address from Health Monitor → Settings → Phone companion (e.g. 192.168.1.42). Useful when a VPN or the Wi-Fi network is blocking the search above.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    OutlinedTextField(
                        value = manualHost,
                        onValueChange = { manualHost = it.trim() },
                        label = { Text("Computer's address") },
                        placeholder = { Text("192.168.1.42") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
                    )
                    OutlinedTextField(
                        value = manualCode,
                        onValueChange = { if (it.length <= 6) manualCode = it.filter(Char::isDigit) },
                        label = { Text("6-digit code") },
                        placeholder = { Text("000000") },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
                    )
                    Button(
                        onClick = { vm.pair(manualHost, COMPANION_PORT, manualCode) },
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
                        enabled = manualHost.isNotBlank() && manualCode.length == 6 && !vm.pairBusy,
                    ) { Text(if (vm.pairBusy) "Pairing…" else "Pair") }
                }
                vm.pairMessage?.let { message ->
                    Spacer(Modifier.height(12.dp))
                    Text(message, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}
