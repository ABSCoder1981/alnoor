package com.alnoor.app

import com.alnoor.app.call.CallReason
import com.alnoor.app.call.ClassCall
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ClassCallTest {
    private val id = "0193a3f0-0000-7000-8000-000000000042"

    @Test
    fun readsAClassCall() {
        assertEquals(ClassCall(id, "Hifz Group"), ClassCall.fromMessage(mapOf("type" to "class_call", "sessionId" to id, "classTitle" to "Hifz Group")))
    }

    @Test
    fun readsWhyItRings() {
        fun reason(value: String?) = ClassCall.fromMessage(buildMap { put("type", "class_call"); put("sessionId", id); value?.let { put("reason", it) } })!!.reason
        assertEquals(CallReason.Teacher, reason("teacher"))
        assertEquals(CallReason.Started, reason("started"))
        assertEquals(CallReason.Started, reason(null)) // An older server.
        assertEquals(CallReason.Started, reason("something new"))
    }

    @Test
    fun readsARequestToStartAClass() {
        assertEquals(
            ClassCall(id, "Hifz Group", CallReason.StartClass),
            ClassCall.fromMessage(mapOf("type" to "start_class_call", "classId" to id, "classTitle" to "Hifz Group")),
        )
        assertNull(ClassCall.fromMessage(mapOf("type" to "start_class_call", "sessionId" to id))) // Not a class.
        assertNull(ClassCall.fromMessage(mapOf("type" to "start_class_call", "classId" to "../x")))
        assertNull(ClassCall.fromMessage(mapOf("type" to "class_call", "sessionId" to id, "reason" to "start_class"))) // A session is never started as a class.
    }

    @Test
    fun ignoresOtherOrBrokenMessages() {
        assertNull(ClassCall.fromMessage(emptyMap()))
        assertNull(ClassCall.fromMessage(mapOf("type" to "news", "sessionId" to id)))
        assertNull(ClassCall.fromMessage(mapOf("type" to "class_call")))
        assertNull(ClassCall.fromMessage(mapOf("type" to "class_call", "sessionId" to "../students"))) // Becomes part of a screen address.
    }

    @Test
    fun keepsALongOrMissingTitleHarmless() {
        assertEquals(100, ClassCall.fromMessage(mapOf("type" to "class_call", "sessionId" to id, "classTitle" to "x".repeat(500)))!!.classTitle.length)
        assertEquals("", ClassCall.fromMessage(mapOf("type" to "class_call", "sessionId" to id))!!.classTitle)
    }
}
