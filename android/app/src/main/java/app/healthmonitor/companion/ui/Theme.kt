package app.healthmonitor.companion.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

/** Health Monitor's palette: deep green surfaces with a sage accent (dark) or teal on mist (light). */
private val Dark = darkColorScheme(
    primary = Color(0xFFA9CFAB), onPrimary = Color(0xFF14261C), primaryContainer = Color(0xFF24402F), onPrimaryContainer = Color(0xFFDDEFDF),
    secondary = Color(0xFFD8B78E), onSecondary = Color(0xFF2B1F10), secondaryContainer = Color(0xFF3D3122), onSecondaryContainer = Color(0xFFF1DFC6),
    background = Color(0xFF0C1615), onBackground = Color(0xFFE7EFE4), surface = Color(0xFF0C1615), onSurface = Color(0xFFE7EFE4),
    surfaceVariant = Color(0xFF1F302C), onSurfaceVariant = Color(0xFF9CB1A8), surfaceContainerLowest = Color(0xFF09110F),
    surfaceContainerLow = Color(0xFF111D1B), surfaceContainer = Color(0xFF152421), surfaceContainerHigh = Color(0xFF1A2B28), surfaceContainerHighest = Color(0xFF223532),
    outline = Color(0xFF3A5049), outlineVariant = Color(0xFF283C36), error = Color(0xFFF2A39B), onError = Color(0xFF3B0D08), errorContainer = Color(0xFF5A1E18),
)
private val Light = lightColorScheme(
    primary = Color(0xFF0F6B5C), onPrimary = Color.White, primaryContainer = Color(0xFFCDE9DC), onPrimaryContainer = Color(0xFF062B22),
    secondary = Color(0xFF8A5F2A), onSecondary = Color.White, secondaryContainer = Color(0xFFF4E1C7), onSecondaryContainer = Color(0xFF2C1A05),
    background = Color(0xFFF3F6F4), onBackground = Color(0xFF14201D), surface = Color(0xFFF3F6F4), onSurface = Color(0xFF14201D),
    surfaceVariant = Color(0xFFE2EBE6), onSurfaceVariant = Color(0xFF52665E), surfaceContainerLowest = Color.White,
    surfaceContainerLow = Color(0xFFFAFCFB), surfaceContainer = Color.White, surfaceContainerHigh = Color(0xFFEDF3F0), surfaceContainerHighest = Color(0xFFE4ECE8),
    outline = Color(0xFFB7C8C0), outlineVariant = Color(0xFFD6E2DC),
)

private val base = Typography()
private val type = base.copy(
    headlineMedium = base.headlineMedium.copy(fontWeight = FontWeight.Bold, letterSpacing = (-0.5).sp),
    headlineSmall = base.headlineSmall.copy(fontWeight = FontWeight.Bold, letterSpacing = (-0.3).sp),
    titleLarge = base.titleLarge.copy(fontWeight = FontWeight.SemiBold),
    titleMedium = base.titleMedium.copy(fontWeight = FontWeight.SemiBold),
    labelSmall = TextStyle(fontSize = 11.sp, fontWeight = FontWeight.Bold, letterSpacing = 1.2.sp),
)

@Composable
fun HealthMonitorTheme(content: @Composable () -> Unit) {
    MaterialTheme(colorScheme = if (isSystemInDarkTheme()) Dark else Light, typography = type, content = content)
}
