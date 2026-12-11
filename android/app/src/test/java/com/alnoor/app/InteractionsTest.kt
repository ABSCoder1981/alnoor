package com.alnoor.app

import com.alnoor.app.data.api.ClassComment
import com.alnoor.app.livekit.Interactions
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class InteractionsTest {
    private fun c(id: String, sentAt: String, role: String = "Student") = ClassComment(id, "u", "Aisha", role, id, sentAt)

    @Test
    fun mergeRemovesDuplicatesAndSortsOldestFirst() {
        val merged = Interactions.merge(listOf(c("b", "2026-12-11T10:00:02Z")), listOf(c("a", "2026-12-11T10:00:01Z"), c("b", "2026-12-11T10:00:02Z")))
        assertEquals(listOf("a", "b"), merged.map { it.id })
    }

    @Test
    fun mergeKeepsTheNewestHundred() {
        val many = (0 until 120).map { c("m$it", "2026-12-11T10:%02d:%02dZ".format(it / 60, it % 60)) }
        val merged = Interactions.merge(emptyList(), many)
        assertEquals(100, merged.size)
        assertEquals("m20", merged.first().id)
    }

    @Test
    fun parsesOnlyComments() {
        val json = """{"id":"x","userId":"u","name":"Aisha","role":"Teacher","text":"Salam","sentAt":"2026-12-11T10:00:00Z"}"""
        assertEquals("Salam", Interactions.parseComment(json.encodeToByteArray())?.text)
        assertNull(Interactions.parseComment("""{"type":"muted"}""".encodeToByteArray()))
        assertNull(Interactions.parseComment(json.replace("Teacher", "Admin").encodeToByteArray()))
        assertNull(Interactions.parseComment("not json".encodeToByteArray()))
    }

    @Test
    fun readsTheRaisedHand() {
        assertEquals(1765440000000L, Interactions.handRaisedAt(mapOf("hand" to "1765440000000")))
        assertNull(Interactions.handRaisedAt(mapOf("hand" to "")))
        assertNull(Interactions.handRaisedAt(mapOf("role" to "student")))
        assertNull(Interactions.handRaisedAt(mapOf("hand" to "yes")))
    }
}
