package com.alnoor.app.update

import android.content.pm.PackageInstaller
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** Hands a downloaded, verified APK to Android. The outcome comes back later through [AppUpdater.onInstallResult]. */
fun interface ApkInstaller {
    fun install(apk: File)
}

/**
 * "Please update" (PRD FR-APP-01): asks the server whether a newer app is published, downloads it, checks it and hands
 * it to Android to install. Nothing here is a security boundary: Android installs an update only if it is signed with the
 * same key as the installed app, so a wrong or replaced file is refused by the phone itself. The SHA-256 and size
 * check catches damaged downloads, and the file is always fetched from our own server address (never from an address
 * named in the answer).
 */
class AppUpdater(
    private val baseUrl: () -> String,
    private val installedVersionCode: Long,
    private val downloadDir: File,
    private val installer: ApkInstaller,
    private val canInstallPackages: () -> Boolean,
    private val scope: CoroutineScope,
    /** False in debug builds: they are signed with another key, so Android would refuse the release APK anyway. */
    private val enabled: Boolean = true,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
    private val now: () -> Long = System::currentTimeMillis,
    client: OkHttpClient = OkHttpClient(),
) {
    private val json = Json { ignoreUnknownKeys = true }
    private val checkClient = client.newBuilder().connectTimeout(15, TimeUnit.SECONDS).readTimeout(20, TimeUnit.SECONDS).callTimeout(30, TimeUnit.SECONDS).build()

    // No overall limit for the download (a slow connection may need minutes); a stalled one stops after 30 s without data.
    private val downloadClient = client.newBuilder().connectTimeout(15, TimeUnit.SECONDS).readTimeout(30, TimeUnit.SECONDS).build()

    private val _state = MutableStateFlow<UpdateState>(UpdateState.Idle)
    val state: StateFlow<UpdateState> = _state.asStateFlow()

    private val checkLock = Mutex()
    private var lastCheckAt = -1L
    private var job: Job? = null

    /** Versions the user chose "Later" for. Forgotten when the app is closed, so it asks again next time. */
    private val postponed = mutableSetOf<Long>()

    /** A downloaded and verified APK (so cancelling the system install screen does not mean downloading it again). */
    private var ready: Pair<Long, File>? = null

    private class DownloadCorrupt : IOException("The downloaded file does not match what the server published.")
    private class NotEnoughSpace : IOException("Not enough free space for the update.")

    /** Called whenever the app comes to the foreground. */
    fun onAppStarted() {
        if (!enabled) return
        // The user came back from Android's "Install unknown apps" screen: carry on.
        if (_state.value is UpdateState.NeedsInstallPermission && canInstallPackages()) startUpdate()
        scope.launch { check() }
    }

    /** Asks the server for the newest release. Silent when offline, when nothing is published or when the app is current. */
    suspend fun check(force: Boolean = false) {
        if (!enabled) return
        checkLock.withLock {
            val t = now()
            if (!force && lastCheckAt >= 0 && t - lastCheckAt < CHECK_INTERVAL_MS) return
            if (job?.isActive != true && ready == null) clearDownloads() // leftovers of an earlier update

            val release = try {
                fetchLatest()
            } catch (_: IOException) {
                return // Offline or server busy: no dialog, try again the next time the app opens.
            } catch (_: IllegalArgumentException) {
                return // Unreadable answer or no server address.
            }
            lastCheckAt = t

            val current = _state.value
            if (release == null || !UpdateLogic.isUsable(release) || !UpdateLogic.isNewer(release, installedVersionCode)) {
                if (current is UpdateState.Available) _state.value = UpdateState.Idle
                return
            }
            val required = UpdateLogic.isRequired(release, installedVersionCode)
            if (!required && release.versionCode in postponed) return
            if (current is UpdateState.Idle || current is UpdateState.Available) _state.value = UpdateState.Available(release, required)
        }
    }

    /** "Update now" (also "Try again"). */
    fun startUpdate() {
        val current = _state.value as? UpdateState.Active ?: return
        if (current is UpdateState.Downloading || current is UpdateState.Installing) return
        if (!canInstallPackages()) {
            _state.value = UpdateState.NeedsInstallPermission(current.release, current.required)
            return
        }
        _state.value = UpdateState.Downloading(current.release, current.required, 0)
        job?.cancel()
        job = scope.launch { run(current.release) }
    }

    /** "Later". A required update cannot be postponed. */
    fun postpone() {
        val current = _state.value as? UpdateState.Active ?: return
        if (current.required || current is UpdateState.Downloading || current is UpdateState.Installing) return
        postponed += current.release.versionCode
        _state.value = UpdateState.Idle
    }

    /** Stops a download, or gives up waiting for the system install screen. Goes back to the first question. */
    fun cancel() {
        val current = _state.value as? UpdateState.Active ?: return
        if (current is UpdateState.Downloading || current is UpdateState.Installing) {
            job?.cancel()
            _state.value = UpdateState.Available(current.release, current.required)
        }
    }

    /** The result of the system install, delivered by [InstallResultReceiver]. */
    fun onInstallResult(status: Int) {
        val current = _state.value as? UpdateState.Installing ?: return
        fun failed(reason: UpdateFailure): UpdateState {
            if (reason != UpdateFailure.NoSpace) ready = null // The file may be at fault: download it again on retry.
            return UpdateState.Failed(current.release, current.required, reason)
        }
        _state.value = when (status) {
            PackageInstaller.STATUS_SUCCESS -> UpdateState.Idle // The app is replaced and restarts; nothing to show.
            PackageInstaller.STATUS_FAILURE_ABORTED -> UpdateState.Available(current.release, current.required) // User said no.
            PackageInstaller.STATUS_FAILURE_BLOCKED -> failed(UpdateFailure.InstallBlocked)
            PackageInstaller.STATUS_FAILURE_STORAGE -> failed(UpdateFailure.NoSpace)
            else -> failed(UpdateFailure.Install)
        }
    }

    private suspend fun run(shown: ReleaseInfo) {
        // Ask again now: a newer version may have been published since the dialog opened.
        val release = try {
            fetchLatest()?.takeIf { UpdateLogic.isUsable(it) && UpdateLogic.isNewer(it, installedVersionCode) }
        } catch (_: IOException) {
            return fail(shown, UpdateLogic.isRequired(shown, installedVersionCode), UpdateFailure.Network)
        } catch (_: IllegalArgumentException) {
            return fail(shown, UpdateLogic.isRequired(shown, installedVersionCode), UpdateFailure.Network)
        }
        if (release == null) {
            _state.value = UpdateState.Idle
            return
        }
        val required = UpdateLogic.isRequired(release, installedVersionCode)

        val apk = try {
            ready?.takeIf { (code, file) -> code == release.versionCode && file.isFile }?.second
                ?: download(release, required).also { ready = release.versionCode to it }
        } catch (e: CancellationException) {
            throw e
        } catch (_: DownloadCorrupt) {
            return fail(release, required, UpdateFailure.Corrupt)
        } catch (_: NotEnoughSpace) {
            return fail(release, required, UpdateFailure.NoSpace)
        } catch (_: IOException) {
            return fail(release, required, UpdateFailure.Network)
        }

        _state.value = UpdateState.Installing(release, required)
        try {
            withContext(ioDispatcher) { installer.install(apk) }
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            ready = null
            fail(release, required, UpdateFailure.Install)
        }
    }

    private fun fail(release: ReleaseInfo, required: Boolean, reason: UpdateFailure) {
        _state.value = UpdateState.Failed(release, required, reason)
    }

    private suspend fun fetchLatest(): ReleaseInfo? = withContext(ioDispatcher) {
        val request = Request.Builder().url(endpoint("latest")).header("Accept", "application/json").build()
        checkClient.newCall(request).execute().use { response ->
            when {
                response.code == 404 -> null // Nothing published yet.
                !response.isSuccessful -> throw IOException("HTTP ${response.code}")
                else -> json.decodeFromString<ReleaseInfo>(response.peekBody(MAX_ANSWER_BYTES).string())
            }
        }
    }

    private suspend fun download(release: ReleaseInfo, required: Boolean): File = withContext(ioDispatcher) {
        downloadDir.mkdirs()
        clearDownloads()
        if (downloadDir.usableSpace < release.sizeBytes * 2 + SPACE_MARGIN_BYTES) throw NotEnoughSpace() // The system makes its own copy.

        val part = File(downloadDir, "alnoor-${release.versionCode}.apk.part")
        val digest = MessageDigest.getInstance("SHA-256")
        var total = 0L
        var reported = 0L
        _state.value = UpdateState.Downloading(release, required, 0)
        try {
            // Always our own address: an address inside the answer is never followed.
            val request = Request.Builder().url(endpoint("download")).build()
            downloadClient.newCall(request).execute().use { response ->
                if (!response.isSuccessful) throw IOException("HTTP ${response.code}")
                val body = response.body ?: throw IOException("The server sent an empty answer.")
                body.byteStream().use { input ->
                    part.outputStream().use { output ->
                        val buffer = ByteArray(BUFFER_BYTES)
                        while (true) {
                            ensureActive()
                            val read = input.read(buffer)
                            if (read < 0) break
                            output.write(buffer, 0, read)
                            digest.update(buffer, 0, read)
                            total += read
                            if (total - reported >= PROGRESS_STEP_BYTES) {
                                reported = total
                                _state.value = UpdateState.Downloading(release, required, total)
                            }
                        }
                    }
                }
            }
            if (total != release.sizeBytes || !UpdateLogic.sameHash(hex(digest.digest()), release.sha256)) throw DownloadCorrupt()
            val apk = File(downloadDir, "alnoor-${release.versionCode}.apk")
            if (!part.renameTo(apk)) throw IOException("Could not store the download.")
            apk
        } catch (e: Throwable) {
            part.delete() // Never leave half a file behind (also when cancelled).
            throw e
        }
    }

    private fun clearDownloads() {
        downloadDir.listFiles()?.forEach { it.delete() }
        ready = null
    }

    private fun endpoint(name: String) = "${baseUrl().trim().trimEnd('/')}/api/app/$name"

    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it) }

    private companion object {
        const val CHECK_INTERVAL_MS = 30 * 60 * 1000L
        const val MAX_ANSWER_BYTES = 64L * 1024
        const val BUFFER_BYTES = 64 * 1024
        const val PROGRESS_STEP_BYTES = 128L * 1024
        const val SPACE_MARGIN_BYTES = 20L * 1024 * 1024
    }
}
