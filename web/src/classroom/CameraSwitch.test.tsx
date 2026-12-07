import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CameraSwitch, type SwitchableCamera } from './CameraSwitch'

type Cam = { deviceId: string; facingMode?: string }

/** A fake camera: restartTrack picks the device like a browser would (ideal facing; falls back to the current one). */
function fakeCamera(cams: Cam[], start: Cam, fail = false) {
  let current = start
  const track = {
    mediaStreamTrack: { getSettings: () => ({ deviceId: current.deviceId, facingMode: current.facingMode }) } as unknown as MediaStreamTrack,
    restartTrack: vi.fn(async (o?: { facingMode?: string; deviceId?: string }) => {
      if (fail) throw new Error('NotReadableError')
      current = cams.find((c) => (o?.deviceId ? c.deviceId === o.deviceId : c.facingMode === o?.facingMode)) ?? current
    }),
  }
  return track as SwitchableCamera & { restartTrack: ReturnType<typeof vi.fn> }
}

function stubDevices(cams: Cam[]) {
  vi.stubGlobal('navigator', {
    mediaDevices: {
      enumerateDevices: async () => cams.map((c) => ({ kind: 'videoinput', deviceId: c.deviceId, label: '', groupId: '' })),
      addEventListener: () => {},
      removeEventListener: () => {},
    },
  })
}

const phone = [
  { deviceId: 'front', facingMode: 'user' },
  { deviceId: 'back', facingMode: 'environment' },
]

describe('CameraSwitch', () => {
  beforeEach(() => stubDevices(phone))
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('switches a phone between the front and the back camera, keeping the camera running', async () => {
    const track = fakeCamera(phone, phone[0])
    const onSwitched = vi.fn()
    render(<CameraSwitch track={track} onSwitched={onSwitched} />)

    await userEvent.click(await screen.findByRole('button', { name: 'Use back camera' }))
    expect(track.restartTrack).toHaveBeenLastCalledWith({ facingMode: 'environment' })
    expect(await screen.findByRole('button', { name: 'Use front camera' })).toBeTruthy()
    expect(onSwitched).toHaveBeenCalledTimes(1)

    await userEvent.click(screen.getByRole('button', { name: 'Use front camera' }))
    expect(track.restartTrack).toHaveBeenLastCalledWith({ facingMode: 'user' })
    expect(await screen.findByRole('button', { name: 'Use back camera' })).toBeTruthy()
  })

  it('is hidden while the camera is off', async () => {
    render(<CameraSwitch track={undefined} />)
    await new Promise((r) => setTimeout(r, 0))
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('is hidden on a device with only one camera', async () => {
    const single = [{ deviceId: 'cam' }]
    stubDevices(single)
    render(<CameraSwitch track={fakeCamera(single, single[0])} />)
    await new Promise((r) => setTimeout(r, 0))
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('moves to the next camera on a computer whose webcams do not say front or back', async () => {
    const webcams = [{ deviceId: 'built-in' }, { deviceId: 'usb' }]
    stubDevices(webcams)
    const track = fakeCamera(webcams, webcams[0])
    render(<CameraSwitch track={track} />)

    await userEvent.click(await screen.findByRole('button', { name: 'Switch camera' }))
    await waitFor(() => expect(track.restartTrack).toHaveBeenLastCalledWith({ deviceId: 'usb' }))
    expect(track.mediaStreamTrack.getSettings().deviceId).toBe('usb')
  })

  it('explains when the camera cannot be switched', async () => {
    render(<CameraSwitch track={fakeCamera(phone, phone[0], true)} />)

    await userEvent.click(await screen.findByRole('button', { name: 'Use back camera' }))
    expect((await screen.findByRole('alert')).textContent).toMatch(/Could not switch the camera/)
    expect(screen.getByRole('button', { name: 'Use back camera' })).toBeTruthy()
  })
})
