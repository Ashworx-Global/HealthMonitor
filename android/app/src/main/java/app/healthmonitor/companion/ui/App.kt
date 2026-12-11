package app.healthmonitor.companion.ui

import androidx.activity.compose.BackHandler
import androidx.compose.runtime.Composable

/** Routes between screens; the system back button behaves like the in-app back arrow. */
@Composable
fun HealthMonitorApp(vm: AppViewModel) {
    val screen = vm.screen
    BackHandler(enabled = screen != Screen.Home && screen != Screen.FoodHome) { vm.back() }
    when (screen) {
        Screen.Home -> HomeScreen(vm)
        Screen.FoodHome -> FoodScreen(vm)
        Screen.ActiveWorkout -> ActiveWorkoutScreen(vm)
        Screen.PickExercise -> PickExerciseScreen(vm)
        Screen.Pair -> PairScreen(vm)
        is Screen.Detail -> DetailScreen(vm, screen.id)
        is Screen.EditWorkout -> EditWorkoutScreen(vm)
    }
}
