package com.alnoor.app

import com.alnoor.app.livekit.ClassroomStatus
import com.alnoor.app.ui.classroom.ClassroomUiRules
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ClassroomUiRulesTest {
    @Test
    fun theScreenStaysOnFromJoiningUntilTheClassEnds() {
        listOf(ClassroomStatus.Joining, ClassroomStatus.Connected, ClassroomStatus.Reconnecting, ClassroomStatus.Rejoining)
            .forEach { assertTrue(it.name, ClassroomUiRules.keepScreenOn(it)) }
        listOf(ClassroomStatus.Idle, ClassroomStatus.Ended, ClassroomStatus.Failed)
            .forEach { assertFalse(it.name, ClassroomUiRules.keepScreenOn(it)) }
    }

    private data class Tile(val id: String, val video: Boolean)

    private fun target(tiles: List<Tile>, id: String?) = ClassroomUiRules.fullscreenTarget(tiles, id, idOf = { it.id }, hasVideo = { it.video })

    @Test
    fun fullScreenShowsTheChosenVideo() {
        val tiles = listOf(Tile("teacher", video = true), Tile("me", video = true), Tile("other", video = false))
        assertEquals(Tile("teacher", true), target(tiles, "teacher"))
        assertEquals(Tile("me", true), target(tiles, "me"))
        assertNull(target(tiles, null))
    }

    @Test
    fun fullScreenEndsByItselfWhenThatVideoIsGone() {
        assertNull(target(listOf(Tile("teacher", video = false)), "teacher")) // Camera turned off (or audio only).
        assertNull(target(listOf(Tile("me", video = true)), "teacher")) // Left the class.
    }

    @Test
    fun showsWaitingTimeInWholeMinutes() {
        assertEquals(1, ClassroomUiRules.waitMinutes(0))
        assertEquals(1, ClassroomUiRules.waitMinutes(60))
        assertEquals(2, ClassroomUiRules.waitMinutes(61))
        assertEquals(3, ClassroomUiRules.waitMinutes(180))
    }
}
