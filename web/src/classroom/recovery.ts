import { DisconnectReason } from 'livekit-client'

/**
 * Network recovery rules (PRD 20.3). The LiveKit SDK first recovers by itself ("Reconnecting…"); only when it gives
 * up does the app rejoin: check the session, get a new token, connect again. Backoff 2, 4, 8, 16, 30 s; stop after
 * 5 attempts or 2 minutes and show "Couldn't connect".
 */
export const rejoinDelaysMs = [2_000, 4_000, 8_000, 16_000, 30_000] as const
export const rejoinWindowMs = 120_000

/** Delay before rejoin attempt number `attempt` (0-based), or null when the app should stop and show FAILED. */
export function nextRejoinDelay(attempt: number, startedAtMs: number, nowMs: number): number | null {
  if (attempt >= rejoinDelaysMs.length) return null
  const delay = rejoinDelaysMs[attempt]
  return nowMs + delay - startedAtMs > rejoinWindowMs ? null : delay
}

export type DisconnectOutcome =
  | { kind: 'ended'; message: string; classEnded: boolean }
  | { kind: 'left' }
  | { kind: 'rejoin' }

/** Intentional disconnects get a clear message and no automatic rejoin (PRD 20.3 rule 6). */
export function disconnectOutcome(reason: DisconnectReason | undefined): DisconnectOutcome {
  switch (reason) {
    case DisconnectReason.CLIENT_INITIATED:
      return { kind: 'left' }
    // classEnded: the class itself is over (ended by the teacher or automatically), shown as a pop-up with End.
    case DisconnectReason.ROOM_DELETED:
      return { kind: 'ended', message: 'The class has ended.', classEnded: true }
    case DisconnectReason.PARTICIPANT_REMOVED:
      return { kind: 'ended', message: 'You were disconnected from the class.', classEnded: false }
    case DisconnectReason.DUPLICATE_IDENTITY:
      return { kind: 'ended', message: 'You joined this class from another tab or device, so this one was closed.', classEnded: false }
    case DisconnectReason.ROOM_CLOSED:
      return { kind: 'ended', message: 'The class has ended.', classEnded: true }
    default:
      return { kind: 'rejoin' }
  }
}

/** API error codes that mean "do not try again" while rejoining. */
export const finalJoinErrors = new Set(['SESSION_NOT_LIVE', 'REMOVED_FROM_SESSION', 'NOT_ENROLLED', 'ACCOUNT_DEACTIVATED', 'NOT_FOUND'])

/**
 * Audio-first fallback (PRD 18.3): after 10 s of a poor connection switch to audio only (once per weak period, so the
 * user can turn video back on); with the own camera on, suggest turning it off and do it after 20 s.
 */
export const audioOnlyAfterMs = 10_000
export const cameraOffAfterMs = 20_000

export interface WeakConnectionActions {
  switchToAudioOnly: boolean
  turnCameraOff: boolean
  suggestCameraOff: boolean
}

export function weakConnectionActions(
  poorSinceMs: number | null,
  nowMs: number,
  state: { cameraOn: boolean; audioOnly: boolean; alreadySwitched: boolean },
): WeakConnectionActions {
  if (poorSinceMs === null) return { switchToAudioOnly: false, turnCameraOff: false, suggestCameraOff: false }
  const poorFor = nowMs - poorSinceMs
  return {
    switchToAudioOnly: poorFor >= audioOnlyAfterMs && !state.audioOnly && !state.alreadySwitched,
    turnCameraOff: poorFor >= cameraOffAfterMs && state.cameraOn,
    suggestCameraOff: state.cameraOn && poorFor < cameraOffAfterMs,
  }
}
