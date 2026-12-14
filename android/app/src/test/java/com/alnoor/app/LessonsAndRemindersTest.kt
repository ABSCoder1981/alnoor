package com.alnoor.app

import com.alnoor.app.data.api.ScheduleEntry
import com.alnoor.app.livekit.Interactions
import com.alnoor.app.reminder.ReminderClass
import com.alnoor.app.reminder.ReminderPlan
import com.alnoor.app.ui.lessons.LessonRules
import com.alnoor.app.ui.lessons.Surahs
import com.alnoor.app.ui.students.WhatsApp
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant

class LessonsAndRemindersTest {
    private fun ms(iso: String) = Instant.parse(iso).toEpochMilli()
    private fun cls(title: String, day: Int, time: String, zone: String = "Asia/Kolkata") = ReminderClass(title, zone, listOf(ScheduleEntry(day, time, 60)))

    @Test
    fun remindsTenMinutesBeforeInTheClassTimeZone() {
        // 2026-12-14 is a Monday; 17:00 in Kolkata is 11:30 UTC.
        val next = ReminderPlan.next(listOf(cls("Hifz", 1, "17:00")), ms("2026-12-14T05:00:00Z"))
        assertEquals(ms("2026-12-14T11:20:00Z"), next?.atMillis)
        assertEquals(listOf("Hifz"), next?.titles)
    }

    @Test
    fun afterTheReminderTheNextOneIsAWeekLater() {
        val classes = listOf(cls("Hifz", 1, "17:00"))
        assertEquals(ms("2026-12-21T11:20:00Z"), ReminderPlan.next(classes, ms("2026-12-14T11:20:00Z"))?.atMillis)
    }

    @Test
    fun aClassJustAfterMidnightRemindsThePreviousDay() {
        // Tuesday 00:05 in Kolkata: reminder Monday 23:55 there = 18:25 UTC.
        val next = ReminderPlan.next(listOf(cls("Early", 2, "00:05")), ms("2026-12-14T18:00:00Z"))
        assertEquals(ms("2026-12-14T18:25:00Z"), next?.atMillis)
    }

    @Test
    fun picksTheEarliestAndJoinsClassesAtTheSameTime() {
        val next = ReminderPlan.next(listOf(cls("Late", 1, "20:00"), cls("A", 0, "18:00"), cls("B", 0, "18:00")), ms("2026-12-12T00:00:00Z"))
        assertEquals(listOf("A", "B"), next?.titles)
        assertEquals(ms("2026-12-13T12:20:00Z"), next?.atMillis) // Sunday = 0.
    }

    @Test
    fun noScheduleOrBadDataMeansNoReminder() {
        assertNull(ReminderPlan.next(emptyList(), 0))
        assertNull(ReminderPlan.next(listOf(cls("X", 1, "17:00", "Nowhere/Land"), cls("Y", 1, "later")), 0))
    }

    @Test
    fun surahTitlesAndAyahRules() {
        assertEquals(114, Surahs.names.size)
        assertEquals("67. Al-Mulk, ayah 1–5", Surahs.title(67, 1, 5))
        assertEquals("1. Al-Fatihah", Surahs.title(1, null, null))
        assertEquals("2. Al-Baqarah, ayah 255", Surahs.title(2, 255, 255))
        assertTrue(LessonRules.validRange(null, null))
        assertTrue(LessonRules.validRange(1, 5))
        assertFalse(LessonRules.validRange(5, 1))
        assertFalse(LessonRules.validRange(null, 5))
        assertFalse(LessonRules.validRange(0, null))
        assertFalse(LessonRules.validRange(1, 287))
    }

    @Test
    fun whatsAppMessageAndHighlight() {
        val text = WhatsApp.signInMessage("Aisha", "+919800000001", "noor-1234", "https://example.test/app")
        assertTrue(text.contains("Phone: +919800000001") && text.contains("Password: noor-1234") && text.contains("https://example.test/app"))
        assertEquals("919800000001", WhatsApp.digits("+91 98000-00001"))
        assertTrue(Interactions.isHighlighted(mapOf("spotlight" to "1")))
        assertFalse(Interactions.isHighlighted(emptyMap()))
    }
}
