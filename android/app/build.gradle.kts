import groovy.json.JsonSlurper

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

// Release settings (PRD section 22.3) come from environment variables set by scripts/build-release-apk.ps1, never
// from files in Git. Without them the release build is still made (CI), but unsigned and with no server address.
fun releaseSetting(name: String): String? = providers.environmentVariable(name).orNull?.takeIf { it.isNotBlank() }

val releaseKeystore = releaseSetting("ALNOOR_KEYSTORE_FILE")
val releaseApiBaseUrl = releaseSetting("ALNOOR_API_BASE_URL") ?: ""
require(releaseApiBaseUrl.isEmpty() || releaseApiBaseUrl.startsWith("https://")) {
    "ALNOOR_API_BASE_URL must start with https:// (release builds allow HTTPS only)."
}

// Firebase project for class calls (PRD FR-NTF-02). The file holds public identifiers, not secrets. Without it the app
// is built with class calls off. Read here instead of with Google's Gradle plugin, which fails when the file is missing.
val firebase: Map<String, String> = file("google-services.json").takeIf { it.exists() }?.let { json ->
    val root = JsonSlurper().parse(json) as Map<*, *>
    val project = root["project_info"] as Map<*, *>
    val client = (root["client"] as List<*>).map { it as Map<*, *> }.firstOrNull {
        val info = it["client_info"] as Map<*, *>
        (info["android_client_info"] as Map<*, *>)["package_name"] == "com.alnoor.app"
    } ?: error("google-services.json has no Android app with the package name com.alnoor.app.")
    mapOf(
        "FIREBASE_APP_ID" to (client["client_info"] as Map<*, *>)["mobilesdk_app_id"].toString(),
        "FIREBASE_API_KEY" to ((client["api_key"] as List<*>).first() as Map<*, *>)["current_key"].toString(),
        "FIREBASE_PROJECT_ID" to project["project_id"].toString(),
        "FIREBASE_SENDER_ID" to project["project_number"].toString(),
    )
}.orEmpty()

android {
    namespace = "com.alnoor.app"
    // Current AndroidX/Compose releases require compiling against API 37.2.
    // targetSdk stays at 36 (PRD section 13); compileSdk does not change runtime behaviour.
    compileSdk {
        version = release(37) {
            minorApiLevel = 2
        }
    }

    defaultConfig {
        applicationId = "com.alnoor.app"
        minSdk = 26
        targetSdk = 36
        // Each release needs a higher versionCode, or phones refuse to install it over the old one.
        versionCode = releaseSetting("ALNOOR_VERSION_CODE")?.toInt() ?: 1
        versionName = releaseSetting("ALNOOR_VERSION_NAME") ?: "0.1.0"
        listOf("FIREBASE_APP_ID", "FIREBASE_API_KEY", "FIREBASE_PROJECT_ID", "FIREBASE_SENDER_ID").forEach {
            buildConfigField("String", it, "\"${firebase[it].orEmpty()}\"")
        }
    }

    signingConfigs {
        if (releaseKeystore != null) {
            create("release") {
                storeFile = file(releaseKeystore)
                storePassword = releaseSetting("ALNOOR_KEYSTORE_PASSWORD")
                keyAlias = releaseSetting("ALNOOR_KEY_ALIAS") ?: "alnoor"
                keyPassword = releaseSetting("ALNOOR_KEY_PASSWORD") ?: releaseSetting("ALNOOR_KEYSTORE_PASSWORD")
            }
        }
    }

    buildTypes {
        debug {
            // Phase 2 test client default: the Android emulator reaches the PC through 10.0.2.2.
            buildConfigField("String", "DEFAULT_DEV_API_BASE_URL", "\"http://10.0.2.2:5080\"")
            // Debug builds let the tester change the server on the login screen.
            buildConfigField("String", "API_BASE_URL", "\"http://10.0.2.2:5080\"")
        }
        release {
            // The Phase 2 test client is not available in release builds.
            buildConfigField("String", "DEFAULT_DEV_API_BASE_URL", "\"\"")
            // The production API (https://...), from ALNOOR_API_BASE_URL. Empty = not configured.
            buildConfigField("String", "API_BASE_URL", "\"$releaseApiBaseUrl\"")
            isMinifyEnabled = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            // Private keystore kept outside Git (scripts/new-release-keystore.ps1).
            signingConfigs.findByName("release")?.let { signingConfig = it }
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }
}

dependencies {
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.material3)
    debugImplementation(libs.androidx.compose.ui.tooling)

    implementation(libs.livekit.android)
    implementation(libs.livekit.android.compose)
    implementation(libs.retrofit)
    implementation(libs.retrofit.kotlinx.serialization)
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.androidx.datastore.preferences)
    implementation(libs.androidx.navigation.compose)
    implementation(libs.tink.android)
    implementation(libs.firebase.messaging)

    testImplementation(libs.junit)
    testImplementation(libs.okhttp.mockwebserver)
    testImplementation(libs.kotlinx.coroutines.test)
}
