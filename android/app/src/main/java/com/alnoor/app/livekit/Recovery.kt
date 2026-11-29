package com.alnoor.app.livekit

import android.media.AudioManager
import io.livekit.android.events.DisconnectReason

/**
 * Network recovery and weak-connection rules (PRD 18.3, 20.3), kept free of Android state so they can be unit tested.
 * The web teacher app uses the same numbers (web/src/classroom/recovery.ts).
 */
object Recovery {
    /** App-level rejoin backoff after the SDK gave up: 2, 4, 8, 16, 30 s; stop after 5 tries or 2 minutes. */
    val rejoinDelaysMs = listOf(2_000L, 4_000L, 8_000L, 16_000L, 30_000L)
    const val REJOIN_WINDOW_MS = 120_000L
    const val MAX_ATTEMPTS = 5

    /** Delay before rejoin attempt [attempt] (0-based), or null when the app should stop and show "Couldn't connect". */
    fun nextRejoinDelay(attempt: Int, startedAtMs: Long, nowMs: Long): Long? {
        val delay = rejoinDelaysMs.getOrNull(attempt) ?: return null
        return if (nowMs + delay - startedAtMs > REJOIN_WINDOW_MS) null else delay
    }

    /** Intentional disconnects end the class screen with a reason and no automatic rejoin (PRD 20.3 rule 6). */
    fun endReasonFor(reason: DisconnectReason?): EndReason? = when (reason) {
        DisconnectReason.ROOM_DELETED, DisconnectReason.ROOM_CLOSED -> EndReason.ClassEnded
        DisconnectReason.PARTICIPANT_REMOVED -> EndReason.Removed
        DisconnectReason.CLIENT_INITIATED -> EndReason.Left
        DisconnectReason.DUPLICATE_IDENTITY -> EndReason.Duplicate
        else -> null // Network trouble: rejoin.
    }

    /** API errors that mean "stop trying" while rejoining. */
    val finalJoinErrors = setOf("SESSION_NOT_LIVE", "REMOVED_FROM_SESSION", "NOT_ENROLLED", "ACCOUNT_DEACTIVATED", "NOT_FOUND", "FORBIDDEN")

    /** After a full rejoin the mic comes back only if it was on and the teacher had not muted it (rule 4). */
    fun restoreMicAfterRejoin(micWasOn: Boolean, mutedByTeacher: Boolean) = micWasOn && !mutedByTeacher

    const val AUDIO_ONLY_AFTER_MS = 10_000L
    const val CAMERA_OFF_AFTER_MS = 20_000L

    data class WeakActions(val switchToAudioOnly: Boolean, val turnCameraOff: Boolean, val suggestCameraOff: Boolean)

    /** Audio only after 10 s of a poor connection (once per weak period); camera suggested off, then off after 20 s. */
    fun weakConnectionActions(poorSinceMs: Long?, nowMs: Long, cameraOn: Boolean, audioOnly: Boolean, alreadySwitched: Boolean): WeakActions {
        if (poorSinceMs == null) return WeakActions(false, false, false)
        val poorFor = nowMs - poorSinceMs
        return WeakActions(
            switchToAudioOnly = poorFor >= AUDIO_ONLY_AFTER_MS && !audioOnly && !alreadySwitched,
            turnCameraOff = poorFor >= CAMERA_OFF_AFTER_MS && cameraOn,
            suggestCameraOff = cameraOn && poorFor < CAMERA_OFF_AFTER_MS,
        )
    }

    /**
     * A phone call has the microphone (PRD 20.4). Read from the system audio mode, which needs no phone permission.
     * Our own calls use MODE_IN_COMMUNICATION, so they never count.
     */
    fun isPhoneCall(audioMode: Int) = audioMode == AudioManager.MODE_IN_CALL || audioMode == AudioManager.MODE_CALL_SCREENING
}
