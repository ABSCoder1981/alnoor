package com.alnoor.app.update

import kotlinx.serialization.Serializable

/** What the server says about the newest published app (GET /api/app/latest, PRD FR-APP-01). */
@Serializable
data class ReleaseInfo(
    val versionCode: Long,
    val versionName: String,
    /** Apps older than this must update; they cannot postpone. 0 = nobody is forced. */
    val minVersionCode: Long = 0,
    val sizeBytes: Long,
    val sha256: String,
    val releaseNotes: String? = null,
)

/** Why an update did not finish; each has its own plain-language message and a retry. */
enum class UpdateFailure { Network, Corrupt, NoSpace, InstallBlocked, Install }

/** Everything the update dialog needs. [Idle] = nothing to show. [required] updates cannot be postponed. */
sealed interface UpdateState {
    data object Idle : UpdateState

    sealed interface Active : UpdateState {
        val release: ReleaseInfo
        val required: Boolean
    }

    data class Available(override val release: ReleaseInfo, override val required: Boolean) : Active

    /** The phone must first be told, once, that ALNoor may install apps ("Install unknown apps"). */
    data class NeedsInstallPermission(override val release: ReleaseInfo, override val required: Boolean) : Active

    data class Downloading(override val release: ReleaseInfo, override val required: Boolean, val bytes: Long) : Active

    /** The system's "Do you want to update this app?" screen is open (or the update is being applied). */
    data class Installing(override val release: ReleaseInfo, override val required: Boolean) : Active

    data class Failed(override val release: ReleaseInfo, override val required: Boolean, val reason: UpdateFailure) : Active
}

/** The rules, free of Android so they can be tested. */
object UpdateLogic {
    private val sha256Pattern = Regex("^[0-9a-fA-F]{64}$")
    private const val MAX_APK_BYTES = 500L * 1024 * 1024

    /** A release the app should take seriously: well-formed numbers and a SHA-256 to check the download against. */
    fun isUsable(release: ReleaseInfo): Boolean =
        release.versionCode > 0 && release.sizeBytes in 1..MAX_APK_BYTES && sha256Pattern.matches(release.sha256)

    fun isNewer(release: ReleaseInfo, installedVersionCode: Long): Boolean = release.versionCode > installedVersionCode

    /** An app older than the minimum cannot postpone the update. */
    fun isRequired(release: ReleaseInfo, installedVersionCode: Long): Boolean = installedVersionCode < release.minVersionCode

    fun sameHash(actualHex: String, expectedHex: String): Boolean = actualHex.equals(expectedHex, ignoreCase = true)

    /** Whole megabytes for the dialog ("55 MB"); never 0 for a real file. */
    fun megabytes(bytes: Long): Int = ((bytes + 524_288) / 1_048_576).toInt().coerceAtLeast(1)

    fun percent(bytes: Long, total: Long): Int = if (total <= 0) 0 else (bytes * 100 / total).toInt().coerceIn(0, 100)
}
