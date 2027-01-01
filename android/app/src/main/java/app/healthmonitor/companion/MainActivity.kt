package app.healthmonitor.companion

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Surface
import androidx.compose.ui.Modifier
import app.healthmonitor.companion.rest.RestTimer
import app.healthmonitor.companion.ui.AppViewModel
import app.healthmonitor.companion.ui.HealthMonitorApp
import app.healthmonitor.companion.ui.HealthMonitorTheme

class MainActivity : ComponentActivity() {
    private val viewModel: AppViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            HealthMonitorTheme {
                Surface(modifier = Modifier.fillMaxSize()) {
                    HealthMonitorApp(viewModel)
                }
            }
        }
    }

    override fun onStart() { super.onStart(); RestTimer.appOpened(this) }
    override fun onResume() { super.onResume(); viewModel.onResumed() }
    override fun onStop() { RestTimer.appInFront = false; super.onStop() }
}
