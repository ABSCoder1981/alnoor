package com.alnoor.app

import android.app.Application
import android.content.Context
import android.os.Build
import androidx.core.content.pm.PackageInfoCompat
import com.alnoor.app.call.ClassCalls
import com.alnoor.app.call.PushRegistration
import com.alnoor.app.data.api.AlNoorApi
import com.alnoor.app.data.auth.AuthRepository
import com.alnoor.app.data.auth.EncryptedRefreshTokenStore
import com.alnoor.app.livekit.ClassroomManager
import com.alnoor.app.livekit.ClassroomService
import com.alnoor.app.update.AppUpdater
import com.alnoor.app.update.PackageApkInstaller
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import java.io.File

/**
 * Manual dependency container (one instance per process). Kept deliberately small; see docs/adr/0002 for why
 * Hilt is not used yet.
 */
class AppContainer(context: Context, application: Application) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    /** Debug builds let testers point the app at a PC on the same Wi-Fi; release builds use the built-in address. */
    var apiBaseUrl: String
        get() = if (BuildConfig.DEBUG) prefs.getString(KEY_API_URL, null) ?: BuildConfig.API_BASE_URL else BuildConfig.API_BASE_URL
        set(value) {
            if (BuildConfig.DEBUG) prefs.edit().putString(KEY_API_URL, value.trim()).apply()
        }

    val auth = AuthRepository(
        baseUrl = { apiBaseUrl },
        tokenStore = EncryptedRefreshTokenStore(context.applicationContext),
        deviceInfo = "${Build.MANUFACTURER} ${Build.MODEL} / Android ${Build.VERSION.RELEASE}".take(100),
    )

    /** Protected API calls share the authenticated client (bearer token + refresh on 401). */
    val api = AlNoorApi(baseUrl = { apiBaseUrl }, client = auth.authenticatedClient)

    val classroom = ClassroomManager(application, api)

    private val mainScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    /** The teacher started a class: this phone rings (PRD FR-NTF-02). */
    val calls = ClassCalls(context.applicationContext, mainScope)
    val push = PushRegistration(context.applicationContext, auth, api, mainScope)

    /** "Please update" (PRD FR-APP-01). Off in debug builds: they are signed with another key than the published APK. */
    val updater = AppUpdater(
        baseUrl = { apiBaseUrl },
        installedVersionCode = installedVersionCode(context),
        downloadDir = File(context.filesDir, "update"),
        installer = PackageApkInstaller(context.applicationContext),
        canInstallPackages = { context.packageManager.canRequestPackageInstalls() },
        scope = mainScope,
        enabled = !BuildConfig.DEBUG,
    )

    private companion object {
        const val KEY_API_URL = "api_base_url"

        /** If the version cannot be read, report the highest possible one so that no update is ever offered. */
        @Suppress("DEPRECATION")
        fun installedVersionCode(context: Context): Long = runCatching {
            PackageInfoCompat.getLongVersionCode(context.packageManager.getPackageInfo(context.packageName, 0))
        }.getOrDefault(Long.MAX_VALUE)
    }
}

class ALNoorApplication : Application() {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        container = AppContainer(this, this)
        ClassroomService.createChannel(this)
    }
}
