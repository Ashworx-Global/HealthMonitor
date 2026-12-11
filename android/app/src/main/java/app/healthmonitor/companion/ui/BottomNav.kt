package app.healthmonitor.companion.ui

import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable

/** Shown on both top-level screens; Training and Food never cover each other's history. */
@Composable
fun BottomNav(current: Screen, onSelect: (Screen) -> Unit) {
    NavigationBar {
        NavigationBarItem(
            selected = current == Screen.Home,
            onClick = { onSelect(Screen.Home) },
            icon = { Text("🏋") },
            label = { Text("Training") },
        )
        NavigationBarItem(
            selected = current == Screen.FoodHome,
            onClick = { onSelect(Screen.FoodHome) },
            icon = { Text("🍽") },
            label = { Text("Food") },
        )
    }
}
