plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// versionCode must strictly increase for a phone to accept an update, so it's tied to something that only
// goes up on its own: the number of commits. versionName adds the short commit sha so two builds are never
// mistaken for the same one. Falls back to 1 / "dev" when building from a source tree with no git history.
val gitCommitCount: Int = providers.exec {
    commandLine("git", "rev-list", "--count", "HEAD")
    isIgnoreExitValue = true
}.standardOutput.asText.map { it.trim().toIntOrNull() ?: 1 }.getOrElse(1)
val gitShortSha: String = providers.exec {
    commandLine("git", "rev-parse", "--short=7", "HEAD")
    isIgnoreExitValue = true
}.standardOutput.asText.map { it.trim().ifBlank { "dev" } }.getOrElse("dev")

// The product version lives in ../VERSION so the desktop app and this app are numbered together.
val appVersion: String = rootProject.file("../VERSION").takeIf { it.exists() }?.readText()?.trim() ?: "0.0.0"

android {
    namespace = "app.healthmonitor.companion"
    compileSdk = 36
    defaultConfig {
        applicationId = "app.healthmonitor.companion"
        minSdk = 26
        targetSdk = 36
        versionCode = gitCommitCount
        versionName = "$appVersion+$gitCommitCount.$gitShortSha"
    }
    // A phone only accepts an update signed with the same key as the installed app. Release builds on GitHub use the key
    // stored in the repository secrets (see RELEASING.md); a build on your own machine uses the local debug key.
    val releaseKeystore = System.getenv("ANDROID_KEYSTORE_FILE")
    signingConfigs {
        if (releaseKeystore != null) create("shared") {
            storeFile = file(releaseKeystore)
            storePassword = System.getenv("ANDROID_KEYSTORE_PASSWORD")
            keyAlias = System.getenv("ANDROID_KEY_ALIAS")
            keyPassword = System.getenv("ANDROID_KEY_PASSWORD")
        }
    }
    buildTypes {
        // No Play Store: the build is installed directly (USB, or pushed from the desktop app).
        release { isMinifyEnabled = false; signingConfig = signingConfigs.getByName(if (releaseKeystore != null) "shared" else "debug") }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildFeatures { compose = true }
    testOptions { unitTests.isReturnDefaultValues = true }
}

kotlin { compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) } }

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2025.06.00")
    implementation(composeBom)
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-core")
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.9.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
    // Reads the night's sleep that Garmin Connect writes into Health Connect.
    implementation("androidx.health.connect:connect-client:1.1.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
}
