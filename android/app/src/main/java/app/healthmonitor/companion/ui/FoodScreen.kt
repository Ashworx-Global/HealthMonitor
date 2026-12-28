package app.healthmonitor.companion.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.material3.FilterChip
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
import androidx.compose.ui.unit.dp
import app.healthmonitor.companion.model.MealTemplate
import app.healthmonitor.companion.model.NutritionCategory
import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.NutritionPreset
import app.healthmonitor.companion.model.ServingOption
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter

private val timeFormat = DateTimeFormatter.ofPattern("HH:mm")
/** Local calendar day (yyyy-MM-dd) of an ISO instant, for "today's log" grouping. */
private fun localDay(instant: String): String = runCatching { OffsetDateTime.parse(instant).toLocalDate().toString() }.getOrDefault("")

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun FoodScreen(vm: AppViewModel) {
    val today = OffsetDateTime.now().toLocalDate().toString()
    val todaysLog = vm.nutritionHistory.filter { localDay(it.loggedAt) == today }
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("HM Food", fontWeight = FontWeight.Bold) },
                actions = { TextButton(onClick = { vm.go(Screen.Pair) }) { Text(vm.pairing?.serverName ?: "Pair a phone") } },
            )
        },
        bottomBar = { BottomNav(Screen.FoodHome) { vm.go(it) } },
    ) { padding ->
        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(padding),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            if (vm.pendingUpdate != null) item { UpdateBanner(vm) }
            if (vm.pairing != null) {
                item {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Column {
                            Text(vm.syncMessage ?: "Paired with ${vm.pairing?.serverName}.", style = MaterialTheme.typography.bodySmall)
                            if (vm.nutritionPending > 0) Text("${vm.nutritionPending} not backed up yet", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.secondary)
                        }
                        TextButton(onClick = { vm.sync() }, enabled = !vm.syncing) { Text(if (vm.syncing) "Syncing…" else "Sync now") }
                    }
                }
            } else if (vm.syncMessage != null) {
                item { Text(vm.syncMessage ?: "", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            }

            // What was just logged comes first: with a long quick-add list it used to sit off-screen, so a tap looked like it did nothing.
            vm.foodMessage?.let { message -> item { Text(message, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.primary) } }
            item { Text("Today", style = MaterialTheme.typography.titleMedium) }
            if (todaysLog.isEmpty()) item { Text("Nothing logged yet today.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            items(todaysLog, key = { it.id }) { entry -> LogRow(entry) { vm.deleteNutritionEntry(entry.id) } }

            item { Text("Quick add", style = MaterialTheme.typography.titleMedium) }
            items(vm.nutritionLibrary.presets, key = { it.id }) { preset -> PresetRow(preset) { serving -> vm.logPreset(preset, serving) } }

            if (vm.nutritionLibrary.mealTemplates.isNotEmpty()) {
                item { Text("Meal combos", style = MaterialTheme.typography.titleMedium) }
                items(vm.nutritionLibrary.mealTemplates, key = { it.id }) { template -> MealTemplateRow(template) { vm.logMealTemplate(template) } }
            }

            item { Text("Add something else", style = MaterialTheme.typography.titleMedium) }
            item { CustomAddRow { name, category, volumeMl, quantity -> vm.logCustom(name, category, volumeMl, quantity) } }

            item { Spacer(Modifier.height(16.dp)) }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun PresetRow(preset: NutritionPreset, onLog: (ServingOption) -> Unit) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp)) {
            Text(preset.name, style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.height(6.dp))
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                preset.servings.forEach { serving ->
                    TextButton(onClick = { onLog(serving) }) { Text(serving.volumeMl?.let { "${serving.label} · $it ml" } ?: serving.label) }
                }
            }
        }
    }
}

@Composable
private fun MealTemplateRow(template: MealTemplate, onLog: () -> Unit) {
    Card(onClick = onLog, modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp)) {
            Text(template.name, style = MaterialTheme.typography.titleSmall)
            Text(template.items.joinToString(" · ") { it.name }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun CustomAddRow(onAdd: (name: String, category: NutritionCategory, volumeMl: Int?, quantity: String?) -> Unit) {
    var name by remember { mutableStateOf("") }
    var category by remember { mutableStateOf(NutritionCategory.FOOD) }
    var amount by remember { mutableStateOf("") }
    var useMl by remember { mutableStateOf(false) }
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(value = name, onValueChange = { name = it.take(80) }, label = { Text("What did you have?") }, modifier = Modifier.fillMaxWidth())
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(selected = category == NutritionCategory.FOOD, onClick = { category = NutritionCategory.FOOD }, label = { Text("Food") })
                FilterChip(selected = category == NutritionCategory.DRINK, onClick = { category = NutritionCategory.DRINK; useMl = true }, label = { Text("Drink") })
                FilterChip(selected = useMl, onClick = { useMl = !useMl }, label = { Text("ml") })
            }
            OutlinedTextField(value = amount, onValueChange = { amount = it.take(20) }, label = { Text(if (useMl) "Amount (ml)" else "Quantity (e.g. 2 slices)") }, modifier = Modifier.fillMaxWidth())
            TextButton(onClick = {
                val volumeMl = amount.toIntOrNull()?.takeIf { useMl }
                val quantity = amount.takeIf { !useMl }
                onAdd(name, category, volumeMl, quantity)
                name = ""; amount = ""
            }, enabled = name.isNotBlank()) { Text("Add") }
        }
    }
}

@Composable
private fun LogRow(entry: NutritionEntry, onDelete: () -> Unit) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.padding(12.dp).fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Column {
                Text(entry.name, style = MaterialTheme.typography.bodyMedium)
                Text(
                    "${runCatching { OffsetDateTime.parse(entry.loggedAt).format(timeFormat) }.getOrDefault("")} · ${entry.amountLabel}".trim(' ', '·'),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (!entry.synced) Text(if (entry.syncError != null) "Sync failed" else "Not synced", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.error)
            }
            TextButton(onClick = onDelete) { Text("Remove") }
        }
    }
}
