package com.alnoor.app

import android.media.AudioManager
import com.alnoor.app.data.api.AlNoorApi
import com.alnoor.app.livekit.EndReason
import com.alnoor.app.livekit.Recovery
import com.alnoor.app.ui.common.Formats
import io.livekit.android.events.DisconnectReason
import kotlinx.coroutines.test.runTest
import okhttp3.OkHttpClient
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RecoveryTest {
    @Test
    fun rejoinWaits2_4_8_16_30SecondsThenStops() {
        var now = 0L
        val delays = (0..5).map { attempt -> Recovery.nextRejoinDelay(attempt, 0, now)?.also { now += it } }
        assertEquals(listOf(2_000L, 4_000L, 8_000L, 16_000L, 30_000L, null), delays)
    }

    @Test
    fun rejoinStopsAfterTwoMinutes() {
        assertNull(Recovery.nextRejoinDelay(2, startedAtMs = 0, nowMs = 115_000))
        assertEquals(2_000L, Recovery.nextRejoinDelay(0, 0, 0))
    }

    @Test
    fun intentionalDisconnectsEndAndNetworkProblemsRejoin() {
        assertEquals(EndReason.ClassEnded, Recovery.endReasonFor(DisconnectReason.ROOM_DELETED))
        assertEquals(EndReason.Removed, Recovery.endReasonFor(DisconnectReason.PARTICIPANT_REMOVED))
        assertEquals(EndReason.Left, Recovery.endReasonFor(DisconnectReason.CLIENT_INITIATED))
        assertEquals(EndReason.Duplicate, Recovery.endReasonFor(DisconnectReason.DUPLICATE_IDENTITY))
        assertNull(Recovery.endReasonFor(DisconnectReason.SIGNAL_CLOSE))
        assertNull(Recovery.endReasonFor(DisconnectReason.UNKNOWN_REASON))
        assertNull(Recovery.endReasonFor(null))
    }

    @Test
    fun micIsRestoredOnlyIfItWasOnAndNotMutedByTheTeacher() {
        assertTrue(Recovery.restoreMicAfterRejoin(micWasOn = true, mutedByTeacher = false))
        assertFalse(Recovery.restoreMicAfterRejoin(micWasOn = true, mutedByTeacher = true))
        assertFalse(Recovery.restoreMicAfterRejoin(micWasOn = false, mutedByTeacher = false))
    }

    @Test
    fun weakConnectionSwitchesToAudioOnlyOnceThenTurnsCameraOff() {
        assertFalse(Recovery.weakConnectionActions(null, 60_000, cameraOn = true, audioOnly = false, alreadySwitched = false).switchToAudioOnly)
        assertFalse(Recovery.weakConnectionActions(0, 9_999, cameraOn = false, audioOnly = false, alreadySwitched = false).switchToAudioOnly)
        assertTrue(Recovery.weakConnectionActions(0, 10_000, cameraOn = false, audioOnly = false, alreadySwitched = false).switchToAudioOnly)
        assertFalse(Recovery.weakConnectionActions(0, 15_000, cameraOn = false, audioOnly = false, alreadySwitched = true).switchToAudioOnly)
        assertTrue(Recovery.weakConnectionActions(0, 5_000, cameraOn = true, audioOnly = false, alreadySwitched = false).suggestCameraOff)
        assertTrue(Recovery.weakConnectionActions(0, 20_000, cameraOn = true, audioOnly = true, alreadySwitched = true).turnCameraOff)
    }

    @Test
    fun onlyRealPhoneCallsPauseTheClass() {
        assertTrue(Recovery.isPhoneCall(AudioManager.MODE_IN_CALL))
        assertFalse(Recovery.isPhoneCall(AudioManager.MODE_IN_COMMUNICATION)) // Our own call.
        assertFalse(Recovery.isPhoneCall(AudioManager.MODE_NORMAL))
        assertFalse(Recovery.isPhoneCall(AudioManager.MODE_RINGTONE))
    }
}

class DurationFormatTest {
    @Test
    fun formatsSecondsMinutesAndHours() {
        assertEquals(listOf("45 s", "1 min", "58 min", "1 h", "1 h 5 min"), listOf(45, 60, 3480, 3600, 3900).map(Formats::duration))
    }
}

class AttendanceApiTest {
    @Test
    fun parsesStudentHistoryAndUsesTheDocumentedPath() = runTest {
        val server = MockWebServer().apply { start() }
        try {
            server.enqueue(
                MockResponse().setBody(
                    """{"items":[{"sessionId":"s1","classId":"c1","classTitle":"Tajweed","startedAt":"2026-11-29T11:30:00Z","endedAt":"2026-11-29T12:30:00Z","status":"Present","durationSeconds":3000}],"page":1,"pageSize":50,"totalCount":1}""",
                ),
            )
            val api = AlNoorApi(baseUrl = { server.url("/").toString() }, client = OkHttpClient())

            val page = api.require { studentAttendance("u1") }

            assertEquals(1, page.totalCount)
            assertTrue(page.items.single().isPresent)
            assertEquals("/api/students/u1/attendance?page=1&pageSize=50", server.takeRequest().path)
        } finally {
            server.shutdown()
        }
    }
}
