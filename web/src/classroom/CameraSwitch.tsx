import { useEffect, useState } from 'react'

type Facing = 'user' | 'environment'

/** The part of LiveKit's LocalVideoTrack this needs (kept small so it can be tested without the SDK). */
export interface SwitchableCamera {
  readonly mediaStreamTrack: MediaStreamTrack
  restartTrack(options?: { facingMode?: Facing; deviceId?: string }): Promise<void>
}

async function videoInputs(): Promise<MediaDeviceInfo[]> {
  const devices = (await navigator.mediaDevices?.enumerateDevices?.()) ?? []
  return devices.filter((d) => d.kind === 'videoinput')
}

/** 'user' = front, 'environment' = back; undefined when the camera does not say (most computer webcams). */
function facingOf(track: SwitchableCamera): Facing | undefined {
  const facing = track.mediaStreamTrack.getSettings().facingMode
  return facing === 'user' || facing === 'environment' ? facing : undefined
}

/**
 * Front/back camera for the teacher (PRD FR-LIVE-03a). Shown only while the camera is on and the
 * device has more than one camera. Phones switch by facing mode; a computer with two webcams that report no facing
 * moves to the next camera ("Switch camera"). The camera keeps running, so students keep seeing the video.
 */
export function CameraSwitch({
  track,
  disabled,
  onSwitched,
}: {
  /** Your camera track while the camera is on; undefined hides the button. */
  track: SwitchableCamera | undefined
  disabled?: boolean
  /** Lets the room redraw the video tiles, so your own view is mirrored only for the front camera. */
  onSwitched?: () => void
}) {
  const [cameraCount, setCameraCount] = useState(0)
  const [busy, setBusy] = useState(false)
  // Tied to the track it happened on, so turning the camera off and on again clears it.
  const [failedOn, setFailedOn] = useState<SwitchableCamera | null>(null)

  // Count cameras once the camera is on (before permission some browsers list only a placeholder), and on plug/unplug.
  useEffect(() => {
    if (!track) return
    let active = true
    const count = () => {
      videoInputs()
        .then((cams) => {
          if (active) setCameraCount(cams.length)
        })
        .catch(() => {
          if (active) setCameraCount(0)
        })
    }
    count()
    navigator.mediaDevices?.addEventListener?.('devicechange', count)
    return () => {
      active = false
      navigator.mediaDevices?.removeEventListener?.('devicechange', count)
    }
  }, [track])

  if (!track || cameraCount < 2) return null

  // Read from the camera itself on every render, so it is right after a switch and after the camera restarts.
  const facing = facingOf(track)

  async function flip(camera: SwitchableCamera) {
    const before = camera.mediaStreamTrack.getSettings().deviceId
    setBusy(true)
    setFailedOn(null)
    try {
      await camera.restartTrack({ facingMode: facing === 'environment' ? 'user' : 'environment' })
      if (before && camera.mediaStreamTrack.getSettings().deviceId === before) {
        // No camera reports that facing (e.g. two webcams on a computer): move to the next camera instead.
        const cams = await videoInputs()
        const target = cams[(cams.findIndex((c) => c.deviceId === before) + 1) % cams.length]
        if (target && target.deviceId !== before) await camera.restartTrack({ deviceId: target.deviceId })
      }
      onSwitched?.()
    } catch {
      setFailedOn(camera)
    } finally {
      setBusy(false)
    }
  }

  const label = facing === 'user' ? 'Use back camera' : facing === 'environment' ? 'Use front camera' : 'Switch camera'
  return (
    <>
      <button type="button" className="secondary" disabled={disabled || busy} onClick={() => void flip(track)}>
        {busy ? 'Switching…' : label}
      </button>
      {failedOn === track && (
        <p className="error camera-switch-error" role="alert">
          Could not switch the camera. Another app may be using it.
        </p>
      )}
    </>
  )
}
