package com.alnoor.app

import android.content.pm.PackageInstaller
import com.alnoor.app.update.ApkInstaller
import com.alnoor.app.update.AppUpdater
import com.alnoor.app.update.ReleaseInfo
import com.alnoor.app.update.UpdateFailure
import com.alnoor.app.update.UpdateLogic
import com.alnoor.app.update.UpdateState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import okio.Buffer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.security.MessageDigest

private const val INSTALLED = 26120800L

class UpdateLogicTest {
    private fun release(code: Long = 26120900, min: Long = 0, size: Long = 1000, sha: String = "a".repeat(64)) =
        ReleaseInfo(code, "1.0.3", min, size, sha)

    @Test
    fun onlyAHigherVersionCodeIsAnUpdate() {
        assertTrue(UpdateLogic.isNewer(release(INSTALLED + 1), INSTALLED))
        assertFalse(UpdateLogic.isNewer(release(INSTALLED), INSTALLED))
        assertFalse(UpdateLogic.isNewer(release(INSTALLED - 1), INSTALLED))
    }

    @Test
    fun anUpdateIsRequiredOnlyForAppsOlderThanTheMinimum() {
        assertTrue(UpdateLogic.isRequired(release(min = INSTALLED + 1), INSTALLED))
        assertFalse(UpdateLogic.isRequired(release(min = INSTALLED), INSTALLED))
        assertFalse(UpdateLogic.isRequired(release(min = 0), INSTALLED))
    }

    @Test
    fun malformedReleasesAreNotUsed() {
        assertTrue(UpdateLogic.isUsable(release()))
        assertFalse(UpdateLogic.isUsable(release(code = 0)))
        assertFalse(UpdateLogic.isUsable(release(size = 0)))
        assertFalse(UpdateLogic.isUsable(release(size = 501L * 1024 * 1024)))
        assertFalse(UpdateLogic.isUsable(release(sha = "not-a-hash")))
    }

    @Test
    fun hashesAreComparedIgnoringCase() {
        assertTrue(UpdateLogic.sameHash("ABCDEF", "abcdef"))
        assertFalse(UpdateLogic.sameHash("abcdef", "abcdee"))
    }

    @Test
    fun sizesAreShownInWholeMegabytes() {
        assertEquals(1, UpdateLogic.megabytes(10))
        assertEquals(54, UpdateLogic.megabytes(56_995_762)) // 54.35 MB
        assertEquals(1, UpdateLogic.megabytes(1_048_576))
    }

    @Test
    fun progressIsAPercentageThatNeverLeavesZeroToHundred() {
        assertEquals(0, UpdateLogic.percent(0, 0))
        assertEquals(50, UpdateLogic.percent(500, 1000))
        assertEquals(100, UpdateLogic.percent(2000, 1000))
    }
}

class AppUpdaterTest {
    @get:Rule
    val folder = TemporaryFolder()

    private lateinit var server: MockWebServer
    private val apkBytes = ByteArray(300_000) { (it * 31 % 251).toByte() }
    private val requests = java.util.Collections.synchronizedList(mutableListOf<String>())

    private var latestStatus = 200
    private var latestJson = ""
    private var downloadBytes: ByteArray = apkBytes
    private var downloadStatus = 200

    private class FakeInstaller : ApkInstaller {
        val installed = mutableListOf<ByteArray>()
        var failWith: Exception? = null
        override fun install(apk: File) {
            failWith?.let { throw it }
            installed += apk.readBytes()
        }
    }

    private val installer = FakeInstaller()
    private var canInstall = true
    private var clock = 1_000_000L

    private fun sha(bytes: ByteArray) = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    private fun releaseJson(code: Long = 26120900, name: String = "1.0.3", min: Long = 0, size: Long = apkBytes.size.toLong(), sha: String = sha(apkBytes), notes: String? = "Front and back camera.") =
        """{"versionCode":$code,"versionName":"$name","minVersionCode":$min,"sizeBytes":$size,"sha256":"$sha","releaseNotes":${if (notes == null) "null" else "\"$notes\""},"apkUrl":"http://evil.example/steal.apk"}"""

    @Before
    fun setUp() {
        latestJson = releaseJson()
        server = MockWebServer().apply {
            dispatcher = object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse {
                    requests += request.path.orEmpty()
                    return when (request.path) {
                        "/api/app/latest" -> MockResponse().setResponseCode(latestStatus).setHeader("Content-Type", "application/json").setBody(latestJson)
                        "/api/app/download" -> MockResponse().setResponseCode(downloadStatus).setBody(Buffer().write(downloadBytes))
                        else -> MockResponse().setResponseCode(404)
                    }
                }
            }
            start()
        }
    }

    @After
    fun tearDown() = server.shutdown()

    private fun TestScope.updater(enabled: Boolean = true, baseUrl: () -> String = { server.url("/").toString() }) = AppUpdater(
        baseUrl = baseUrl,
        installedVersionCode = INSTALLED,
        downloadDir = File(folder.root, "update"),
        installer = installer,
        canInstallPackages = { canInstall },
        // Eager, so what the updater launches has finished by the time startUpdate() returns.
        scope = CoroutineScope(SupervisorJob() + UnconfinedTestDispatcher(testScheduler)),
        enabled = enabled,
        ioDispatcher = UnconfinedTestDispatcher(testScheduler),
        now = { clock },
    )

    // --- Checking ----------------------------------------------------------------------------------------------

    @Test
    fun aNewerReleaseIsOfferedAndCanBePostponed() = runTest {
        val updater = updater()

        updater.check()

        val state = updater.state.value as UpdateState.Available
        assertEquals("1.0.3", state.release.versionName)
        assertEquals("Front and back camera.", state.release.releaseNotes)
        assertFalse(state.required)

        updater.postpone()
        assertEquals(UpdateState.Idle, updater.state.value)

        // "Later" is remembered until the app is closed: the next check does not ask again.
        clock += 3_600_000
        updater.check()
        assertEquals(UpdateState.Idle, updater.state.value)
    }

    @Test
    fun theSameOrAnOlderReleaseShowsNothing() = runTest {
        latestJson = releaseJson(code = INSTALLED)
        val updater = updater()
        updater.check()
        assertEquals(UpdateState.Idle, updater.state.value)

        clock += 3_600_000
        latestJson = releaseJson(code = INSTALLED - 1)
        updater.check()
        assertEquals(UpdateState.Idle, updater.state.value)
    }

    @Test
    fun nothingPublishedOfflineOrBrokenAnswersAreSilent() = runTest {
        latestStatus = 404
        val none = updater()
        none.check()
        assertEquals(UpdateState.Idle, none.state.value)

        latestStatus = 500
        val busy = updater()
        busy.check()
        assertEquals(UpdateState.Idle, busy.state.value)

        latestStatus = 200
        latestJson = "this is not json"
        val broken = updater()
        broken.check()
        assertEquals(UpdateState.Idle, broken.state.value)

        latestJson = releaseJson(sha = "short")
        val badHash = updater()
        badHash.check()
        assertEquals(UpdateState.Idle, badHash.state.value)

        val offline = updater(baseUrl = { "http://127.0.0.1:1/" })
        offline.check()
        assertEquals(UpdateState.Idle, offline.state.value)

        val noAddress = updater(baseUrl = { "" })
        noAddress.check()
        assertEquals(UpdateState.Idle, noAddress.state.value)
    }

    @Test
    fun anAppOlderThanTheMinimumMustUpdateAndCannotPostpone() = runTest {
        latestJson = releaseJson(min = INSTALLED + 1)
        val updater = updater()

        updater.check()

        assertTrue((updater.state.value as UpdateState.Available).required)
        updater.postpone()
        assertTrue(updater.state.value is UpdateState.Available)
    }

    @Test
    fun checksAreSpacedOutUnlessForced() = runTest {
        val updater = updater()
        updater.check()
        updater.check()
        assertEquals(1, requests.count { it == "/api/app/latest" })

        clock += 31 * 60_000
        updater.check()
        assertEquals(2, requests.count { it == "/api/app/latest" })

        updater.check(force = true)
        assertEquals(3, requests.count { it == "/api/app/latest" })
    }

    @Test
    fun debugBuildsNeverAsk() = runTest {
        val updater = updater(enabled = false)
        updater.check()
        updater.onAppStarted()
        assertTrue(requests.isEmpty())
        assertEquals(UpdateState.Idle, updater.state.value)
    }

    // --- Downloading and installing ---------------------------------------------------------------------------

    @Test
    fun updateNowDownloadsVerifiesAndHandsTheFileToAndroid() = runTest {
        val updater = updater()
        updater.check()

        updater.startUpdate()

        assertTrue(updater.state.value is UpdateState.Installing)
        assertEquals(1, installer.installed.size)
        assertTrue(apkBytes.contentEquals(installer.installed.single()))
        // Always our own server's address, never the apkUrl the answer carried.
        assertEquals(1, requests.count { it == "/api/app/download" })
        assertEquals(listOf("/api/app/latest", "/api/app/latest", "/api/app/download"), requests)
    }

    @Test
    fun aDamagedDownloadIsRefusedAndRemoved() = runTest {
        downloadBytes = apkBytes.copyOf().also { it[100] = (it[100] + 1).toByte() } // Same size, one byte different.
        val updater = updater()
        updater.check()

        updater.startUpdate()

        assertEquals(UpdateFailure.Corrupt, (updater.state.value as UpdateState.Failed).reason)
        assertTrue(installer.installed.isEmpty())
        assertEquals(emptyList<String>(), File(folder.root, "update").list()?.toList().orEmpty())
    }

    @Test
    fun aTruncatedDownloadIsRefused() = runTest {
        downloadBytes = apkBytes.copyOf(1000)
        val updater = updater()
        updater.check()

        updater.startUpdate()

        assertEquals(UpdateFailure.Corrupt, (updater.state.value as UpdateState.Failed).reason)
        assertTrue(installer.installed.isEmpty())
    }

    @Test
    fun aServerErrorDuringDownloadCanBeRetried() = runTest {
        downloadStatus = 503
        val updater = updater()
        updater.check()
        updater.startUpdate()
        assertEquals(UpdateFailure.Network, (updater.state.value as UpdateState.Failed).reason)

        downloadStatus = 200
        updater.startUpdate()

        assertTrue(updater.state.value is UpdateState.Installing)
        assertEquals(1, installer.installed.size)
    }

    @Test
    fun withoutPermissionToInstallTheUserIsSentToSettingsFirstAndTheUpdateContinuesOnReturn() = runTest {
        canInstall = false
        val updater = updater()
        updater.check()

        updater.startUpdate()

        assertTrue(updater.state.value is UpdateState.NeedsInstallPermission)
        assertEquals(0, requests.count { it == "/api/app/download" }) // Nothing downloaded for nothing.

        canInstall = true // The user switched it on and came back.
        updater.onAppStarted()

        assertTrue(updater.state.value is UpdateState.Installing)
        assertEquals(1, installer.installed.size)
    }

    @Test
    fun aNewerReleasePublishedMeanwhileIsWhatGetsInstalled() = runTest {
        val updater = updater()
        updater.check() // Shows 1.0.3.
        val newer = apkBytes.reversedArray()
        latestJson = releaseJson(code = 26121000, name = "1.0.4", sha = sha(newer))
        downloadBytes = newer

        updater.startUpdate()

        assertEquals(26121000L, (updater.state.value as UpdateState.Installing).release.versionCode)
        assertTrue(newer.contentEquals(installer.installed.single()))
    }

    @Test
    fun ifTheUpdateWasWithdrawnMeanwhileNothingHappens() = runTest {
        val updater = updater()
        updater.check()
        latestStatus = 404

        updater.startUpdate()

        assertEquals(UpdateState.Idle, updater.state.value)
        assertTrue(installer.installed.isEmpty())
    }

    // --- The answer from Android's installer --------------------------------------------------------------------

    private suspend fun TestScope.installing(): AppUpdater {
        val updater = updater()
        updater.check()
        updater.startUpdate()
        assertTrue(updater.state.value is UpdateState.Installing)
        return updater
    }

    @Test
    fun ifTheUserDeclinesAndroidsScreenTheyAreAskedAgainWithoutDownloadingAgain() = runTest {
        val updater = installing()

        updater.onInstallResult(PackageInstaller.STATUS_FAILURE_ABORTED)
        assertTrue(updater.state.value is UpdateState.Available)

        updater.startUpdate()

        assertTrue(updater.state.value is UpdateState.Installing)
        assertEquals(2, installer.installed.size)
        assertEquals(1, requests.count { it == "/api/app/download" })
    }

    @Test
    fun failuresFromAndroidGetTheirOwnMessage() = runTest {
        val blocked = installing()
        blocked.onInstallResult(PackageInstaller.STATUS_FAILURE_BLOCKED)
        assertEquals(UpdateFailure.InstallBlocked, (blocked.state.value as UpdateState.Failed).reason)

        val storage = installing()
        storage.onInstallResult(PackageInstaller.STATUS_FAILURE_STORAGE)
        assertEquals(UpdateFailure.NoSpace, (storage.state.value as UpdateState.Failed).reason)

        val conflict = installing()
        conflict.onInstallResult(PackageInstaller.STATUS_FAILURE_CONFLICT)
        assertEquals(UpdateFailure.Install, (conflict.state.value as UpdateState.Failed).reason)
    }

    @Test
    fun aSuccessfulInstallShowsNothingAndAStrayResultIsIgnored() = runTest {
        val updater = updater()
        updater.onInstallResult(PackageInstaller.STATUS_FAILURE) // Nothing is installing.
        assertEquals(UpdateState.Idle, updater.state.value)

        val installing = installing()
        installing.onInstallResult(PackageInstaller.STATUS_SUCCESS)
        assertEquals(UpdateState.Idle, installing.state.value)
    }

    @Test
    fun aFailureToStartTheInstallIsReportedAndRetriedWithAFreshDownload() = runTest {
        installer.failWith = IllegalStateException("session")
        val updater = updater()
        updater.check()
        updater.startUpdate()
        assertEquals(UpdateFailure.Install, (updater.state.value as UpdateState.Failed).reason)

        installer.failWith = null
        updater.startUpdate()

        assertTrue(updater.state.value is UpdateState.Installing)
        assertEquals(2, requests.count { it == "/api/app/download" })
    }

    @Test
    fun cancellingTheSystemScreenGoesBackToTheFirstQuestion() = runTest {
        val updater = installing()

        updater.cancel()

        assertNotNull(updater.state.value as? UpdateState.Available)
    }

    @Test
    fun leftoverFilesFromAnEarlierUpdateAreCleanedUp() = runTest {
        val dir = File(folder.root, "update").apply { mkdirs() }
        File(dir, "alnoor-26120700.apk").writeBytes(ByteArray(10))
        File(dir, "alnoor-26120800.apk.part").writeBytes(ByteArray(10))

        updater().check()

        assertEquals(0, dir.listFiles()?.size ?: 0)
    }
}
