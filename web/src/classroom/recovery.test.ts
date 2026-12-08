import { DisconnectReason } from 'livekit-client'
import { describe, expect, it } from 'vitest'
import { disconnectOutcome, nextRejoinDelay, weakConnectionActions } from './recovery'

describe('rejoin backoff (PRD 20.3)', () => {
  it('waits 2, 4, 8, 16, 30 s and then stops', () => {
    const start = 0
    let now = 0
    const delays: (number | null)[] = []
    for (let attempt = 0; attempt < 6; attempt++) {
      const d = nextRejoinDelay(attempt, start, now)
      delays.push(d)
      if (d !== null) now += d
    }
    expect(delays).toEqual([2000, 4000, 8000, 16000, 30000, null])
  })

  it('stops when the next wait would pass 2 minutes', () => {
    expect(nextRejoinDelay(2, 0, 115_000)).toBeNull()
    expect(nextRejoinDelay(0, 0, 0)).toBe(2000)
  })
})

describe('disconnect reasons', () => {
  it('never rejoins after an intentional disconnect', () => {
    expect(disconnectOutcome(DisconnectReason.CLIENT_INITIATED)).toEqual({ kind: 'left' })
    expect(disconnectOutcome(DisconnectReason.ROOM_DELETED).kind).toBe('ended')
    expect(disconnectOutcome(DisconnectReason.PARTICIPANT_REMOVED).kind).toBe('ended')
    expect(disconnectOutcome(DisconnectReason.DUPLICATE_IDENTITY).kind).toBe('ended')
    // Only a class that is over gets the "Class ended" pop-up with End.
    expect(disconnectOutcome(DisconnectReason.ROOM_DELETED)).toMatchObject({ classEnded: true })
    expect(disconnectOutcome(DisconnectReason.ROOM_CLOSED)).toMatchObject({ classEnded: true })
    expect(disconnectOutcome(DisconnectReason.PARTICIPANT_REMOVED)).toMatchObject({ classEnded: false })
    expect(disconnectOutcome(DisconnectReason.DUPLICATE_IDENTITY)).toMatchObject({ classEnded: false })
  })

  it('rejoins after network problems', () => {
    expect(disconnectOutcome(DisconnectReason.UNKNOWN_REASON).kind).toBe('rejoin')
    expect(disconnectOutcome(DisconnectReason.SIGNAL_CLOSE).kind).toBe('rejoin')
    expect(disconnectOutcome(undefined).kind).toBe('rejoin')
  })
})

describe('weak connection fallback (PRD 18.3)', () => {
  const base = { cameraOn: false, audioOnly: false, alreadySwitched: false }

  it('does nothing while the connection is fine', () => {
    expect(weakConnectionActions(null, 50_000, { ...base, cameraOn: true })).toEqual({ switchToAudioOnly: false, turnCameraOff: false, suggestCameraOff: false })
  })

  it('switches to audio only after 10 s, once per weak period', () => {
    expect(weakConnectionActions(0, 9_999, base).switchToAudioOnly).toBe(false)
    expect(weakConnectionActions(0, 10_000, base).switchToAudioOnly).toBe(true)
    expect(weakConnectionActions(0, 15_000, { ...base, alreadySwitched: true }).switchToAudioOnly).toBe(false)
  })

  it('suggests turning the camera off, then turns it off after 20 s', () => {
    expect(weakConnectionActions(0, 5_000, { ...base, cameraOn: true })).toMatchObject({ suggestCameraOff: true, turnCameraOff: false })
    expect(weakConnectionActions(0, 20_000, { ...base, cameraOn: true })).toMatchObject({ turnCameraOff: true })
  })
})
