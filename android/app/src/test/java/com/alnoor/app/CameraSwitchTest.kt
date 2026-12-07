package com.alnoor.app

import android.hardware.camera2.CameraCharacteristics
import com.alnoor.app.livekit.CameraSwitch
import com.alnoor.app.livekit.ClassroomState
import io.livekit.android.room.track.CameraPosition
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CameraSwitchTest {
    private val front = CameraCharacteristics.LENS_FACING_FRONT
    private val back = CameraCharacteristics.LENS_FACING_BACK
    private val external = CameraCharacteristics.LENS_FACING_EXTERNAL

    @Test
    fun switchIsOfferedOnlyWithBothAFrontAndABackCamera() {
        assertTrue(CameraSwitch.hasFrontAndBack(listOf(back, front)))
        assertTrue(CameraSwitch.hasFrontAndBack(listOf(back, back, front, null)))
        assertFalse(CameraSwitch.hasFrontAndBack(listOf(front)))
        assertFalse(CameraSwitch.hasFrontAndBack(listOf(back, back)))
        assertFalse(CameraSwitch.hasFrontAndBack(listOf(front, external, null)))
        assertFalse(CameraSwitch.hasFrontAndBack(emptyList()))
    }

    @Test
    fun switchAlternatesFrontAndBack() {
        assertEquals(CameraPosition.BACK, CameraSwitch.next(CameraPosition.FRONT))
        assertEquals(CameraPosition.FRONT, CameraSwitch.next(CameraPosition.BACK))
    }

    @Test
    fun onlyYourOwnFrontCameraIsMirrored() {
        assertTrue(CameraSwitch.mirror(isLocal = true, position = CameraPosition.FRONT))
        assertFalse(CameraSwitch.mirror(isLocal = true, position = CameraPosition.BACK))
        assertFalse(CameraSwitch.mirror(isLocal = false, position = CameraPosition.FRONT))
    }

    @Test
    fun aClassStartsWithTheFrontCameraAndNoSwitch() {
        val state = ClassroomState()
        assertEquals(CameraPosition.FRONT, state.cameraPosition)
        assertFalse(state.canSwitchCamera)
    }
}
