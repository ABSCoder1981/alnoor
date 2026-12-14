package com.alnoor.app.reminder

import com.alnoor.app.data.api.ScheduleEntry
import kotlinx.serialization.Serializable
import java.time.DayOfWeek
import java.time.Instant
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.temporal.TemporalAdjusters

/** What the phone needs to remember about a class to remind without the network. */
@Serializable
data class ReminderClass(val title: String, val timeZoneId: String, val slots: List<ScheduleEntry>)

/** One reminder: when to show it and for which classes. */
data class Reminder(val atMillis: Long, val titles: List<String>)

/** Class reminders 10 minutes before each weekly slot (owner request 2026-12-14). Pure, so it is unit tested. */
object ReminderPlan {
    const val MINUTES_BEFORE = 10L

    /** The first reminder strictly after [afterMillis], or null when no class has a weekly time. */
    fun next(classes: List<ReminderClass>, afterMillis: Long): Reminder? {
        val after = Instant.ofEpochMilli(afterMillis)
        val candidates = classes.flatMap { c ->
            val zone = runCatching { ZoneId.of(c.timeZoneId) }.getOrNull() ?: return@flatMap emptyList()
            c.slots.mapNotNull { slot -> nextFor(slot, zone, after)?.let { it to c.title } }
        }
        val first = candidates.minOfOrNull { it.first } ?: return null
        return Reminder(first.toEpochMilli(), candidates.filter { it.first == first }.map { it.second }.distinct())
    }

    private fun nextFor(slot: ScheduleEntry, zone: ZoneId, after: Instant): Instant? {
        val time = runCatching { LocalTime.parse(slot.startTimeLocal) }.getOrNull() ?: return null
        // Server numbering: 0 = Sunday … 6 = Saturday.
        val day = if (slot.dayOfWeek == 0) DayOfWeek.SUNDAY else DayOfWeek.of(slot.dayOfWeek)
        // Start a day early so a slot just after midnight (reminder on the previous day) is not skipped.
        var date = after.atZone(zone).toLocalDate().minusDays(1).with(TemporalAdjusters.nextOrSame(day))
        while (true) {
            val at = ZonedDateTime.of(date, time, zone).minusMinutes(MINUTES_BEFORE).toInstant()
            if (at.isAfter(after)) return at
            date = date.plusWeeks(1)
        }
    }
}
