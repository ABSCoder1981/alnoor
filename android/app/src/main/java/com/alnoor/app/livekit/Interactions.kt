package com.alnoor.app.livekit

import com.alnoor.app.data.api.ClassComment
import kotlinx.serialization.json.Json

/**
 * Raise hand and comments in a live class (owner request 2026-12-11). The server checks every request and tells the
 * room: new comments arrive as room data on [COMMENT_TOPIC]; a raised hand is the participant attribute [HAND_ATTRIBUTE].
 * Same rules as the web app (web/src/classroom/comments.ts).
 */
object Interactions {
    const val COMMENT_TOPIC = "alnoor.comments"
    const val HAND_ATTRIBUTE = "hand"
    const val SPOTLIGHT_ATTRIBUTE = "spotlight"
    const val MAX_COMMENT_LENGTH = 300
    private const val MAX_KEPT = 100

    private val json = Json { ignoreUnknownKeys = true }

    /** Adds comments without duplicates (one can arrive from the room and from a reload), oldest first. */
    fun merge(current: List<ClassComment>, incoming: List<ClassComment>): List<ClassComment> =
        (current.associateBy { it.id } + incoming.associateBy { it.id }).values
            .sortedBy { it.sentAt }
            .takeLast(MAX_KEPT)

    /** A comment sent through the room, or null if the data is not one. */
    fun parseComment(data: ByteArray): ClassComment? =
        runCatching { json.decodeFromString<ClassComment>(data.decodeToString()) }.getOrNull()
            ?.takeIf { it.role == "Teacher" || it.role == "Student" }

    /** The teacher shows this participant large for everyone (owner request 2026-12-14). */
    fun isHighlighted(attributes: Map<String, String>): Boolean = attributes[SPOTLIGHT_ATTRIBUTE] == "1"

    /** When the hand went up (ms), or null while it is down. */
    fun handRaisedAt(attributes: Map<String, String>): Long? =
        attributes[HAND_ATTRIBUTE]?.toLongOrNull()?.takeIf { it > 0 }
}
