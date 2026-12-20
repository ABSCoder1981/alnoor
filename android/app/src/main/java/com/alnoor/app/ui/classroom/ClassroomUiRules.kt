package com.alnoor.app.ui.classroom

import com.alnoor.app.livekit.ClassroomStatus
import com.alnoor.app.livekit.RoomParticipant

/** Small classroom screen rules, kept free of Compose so they can be tested. */
object ClassroomUiRules {
    private val inClass = setOf(ClassroomStatus.Joining, ClassroomStatus.Connected, ClassroomStatus.Reconnecting, ClassroomStatus.Rejoining)

    /** The screen stays on from joining until the class ends or the user leaves (owner request 2026-12-08). */
    fun keepScreenOn(status: ClassroomStatus): Boolean = status in inClass

    /**
     * The participant shown full screen, or null when there is nothing to show any more (they left or turned their camera
     * off): the screen then goes back to the normal view by itself.
     */
    fun fullscreenTarget(participants: List<RoomParticipant>, userId: String?): RoomParticipant? =
        fullscreenTarget(participants, userId, idOf = { it.userId }, hasVideo = { it.video != null })

    fun <T> fullscreenTarget(items: List<T>, userId: String?, idOf: (T) -> String, hasVideo: (T) -> Boolean): T? =
        userId?.let { id -> items.firstOrNull { idOf(it) == id && hasVideo(it) } }

    /** Seconds until a student may be rung again, shown as whole minutes: never "0 min". */
    fun waitMinutes(seconds: Int): Int = ((seconds + 59) / 60).coerceAtLeast(1)
}
