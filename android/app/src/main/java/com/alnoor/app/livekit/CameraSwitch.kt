package com.alnoor.app.livekit

import android.content.Context
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraManager
import io.livekit.android.room.track.CameraPosition

/**
 * Front/back camera choice in the classroom (PRD FR-LIVE-03a). The camera starts as the
 * front one; the switch is offered only on devices that have both a front and a back camera.
 */
object CameraSwitch {
    /** True when the lens list has at least one front and one back camera (Camera2 LENS_FACING values). */
    fun hasFrontAndBack(lensFacings: List<Int?>): Boolean =
        lensFacings.contains(CameraCharacteristics.LENS_FACING_FRONT) && lensFacings.contains(CameraCharacteristics.LENS_FACING_BACK)

    fun next(current: CameraPosition): CameraPosition =
        if (current == CameraPosition.FRONT) CameraPosition.BACK else CameraPosition.FRONT

    /** Only your own front camera is shown mirrored (like a mirror); the back camera shows the scene as it is. */
    fun mirror(isLocal: Boolean, position: CameraPosition): Boolean = isLocal && position == CameraPosition.FRONT

    /** Reads the device's cameras; false if they cannot be read (the switch is then simply not shown). */
    fun deviceHasFrontAndBack(context: Context): Boolean = runCatching {
        val manager = context.getSystemService(Context.CAMERA_SERVICE) as CameraManager
        hasFrontAndBack(manager.cameraIdList.map { manager.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING) })
    }.getOrDefault(false)
}
