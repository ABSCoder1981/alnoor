import {
  ConnectionQualityIndicator,
  ParticipantContext,
  TrackToggle,
  useConnectionState,
  useIsSpeaking,
  useLocalParticipant,
  useParticipants,
  useRoomContext,
  useTracks,
} from '@livekit/components-react'
import { useMutation } from '@tanstack/react-query'
import { ConnectionQuality, ConnectionState, ParticipantEvent, RoomEvent, Track, type Participant, type RemoteTrackPublication } from 'livekit-client'
import { useCallback, useEffect, useRef, useState } from 'react'
import { errorText } from '../api/client'
import { sessionsApi } from '../api/endpoints'
import type { Session } from '../api/types'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { ConfirmPopover } from '../components/ConfirmPopover'
import { handRaisedAt, spotlightedId } from './comments'
import { CommentsPanel } from './CommentsPanel'
import { RemindersPanel } from './RemindersPanel'
import { weakConnectionActions } from './recovery'
import { CameraSwitch, type SwitchableCamera } from './CameraSwitch'
import { useScreenWakeLock } from './useScreenWakeLock'
import { VideoStage } from './VideoStage'

const stateLabels: Partial<Record<ConnectionState, string>> = {
  [ConnectionState.Connecting]: 'Joining…',
  [ConnectionState.Connected]: 'Connected',
  [ConnectionState.Reconnecting]: 'Reconnecting…',
  [ConnectionState.SignalReconnecting]: 'Reconnecting…',
  [ConnectionState.Disconnected]: 'Disconnected',
}

type Confirm = { kind: 'end' } | { kind: 'muteAll' } | { kind: 'remove'; userId: string; name: string } | null

/** Teacher's view of the live class: video, participants with moderation, and class controls (PRD 7.4, 11.3). */
export function TeacherRoom({ session, onMicChange }: { session: Session; onMicChange?: (on: boolean) => void }) {
  const room = useRoomContext()
  const state = useConnectionState()
  const { isMicrophoneEnabled, isCameraEnabled, cameraTrack } = useLocalParticipant()
  const [, setCameraSwitches] = useState(0)
  const [audioOnly, setAudioOnly] = useState(false)
  const [weakNotice, setWeakNotice] = useState<string | null>(null)
  const connected = state === ConnectionState.Connected
  const reconnecting = state === ConnectionState.Reconnecting || state === ConnectionState.SignalReconnecting
  // The screen stays on for the whole class (owner request 2026-12-08), also on a phone's browser.
  useScreenWakeLock(state !== ConnectionState.Disconnected)

  // Remember the mic state so an app-level rejoin can restore it (PRD 20.3 rule 4).
  // Braces matter: an effect may only return a cleanup function. Returning onMicChange's value (a boolean) made React
  // call it as a cleanup and crash the whole page as soon as the class connected.
  useEffect(() => {
    onMicChange?.(isMicrophoneEnabled)
  }, [isMicrophoneEnabled, onMicChange])

  // Weak connection (PRD 18.3): audio only after 10 s of Poor; camera off after 20 s.
  const poorSince = useRef<number | null>(null)
  const switchedThisPeriod = useRef(false)
  useEffect(() => {
    const local = room.localParticipant
    const onQuality = (quality: ConnectionQuality) => {
      const poor = quality === ConnectionQuality.Poor || quality === ConnectionQuality.Lost
      if (poor && poorSince.current === null) poorSince.current = Date.now()
      if (!poor) {
        poorSince.current = null
        switchedThisPeriod.current = false
      }
    }
    local.on(ParticipantEvent.ConnectionQualityChanged, onQuality)
    return () => {
      local.off(ParticipantEvent.ConnectionQualityChanged, onQuality)
    }
  }, [room])
  useEffect(() => {
    const timer = setInterval(() => {
      const actions = weakConnectionActions(poorSince.current, Date.now(), {
        cameraOn: room.localParticipant.isCameraEnabled,
        audioOnly,
        alreadySwitched: switchedThisPeriod.current,
      })
      if (actions.switchToAudioOnly) {
        switchedThisPeriod.current = true
        setAudioOnly(true)
        setWeakNotice('Weak connection – switched to audio only to keep sound clear. You can turn video back on.')
      }
      if (actions.turnCameraOff) {
        void room.localParticipant.setCameraEnabled(false)
        setWeakNotice('Weak connection – your camera was turned off to keep your sound clear.')
      } else if (actions.suggestCameraOff) {
        setWeakNotice('Weak connection – turning your camera off will help your students hear you.')
      }
    }, 1_000)
    return () => clearInterval(timer)
  }, [audioOnly, room])
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [notices, setNotices] = useState<string[]>([])
  const cameraTracks = useTracks([{ source: Track.Source.Camera, withPlaceholder: false }])

  // The student the teacher shows large for everyone (owner request 2026-12-14).
  const [spotlight, setSpotlight] = useState<string | null>(null)
  useEffect(() => {
    const read = () => setSpotlight(spotlightedId([...room.remoteParticipants.values()]))
    read()
    const events = [RoomEvent.ParticipantAttributesChanged, RoomEvent.ParticipantConnected, RoomEvent.ParticipantDisconnected, RoomEvent.Connected, RoomEvent.Reconnected] as const
    events.forEach((e) => room.on(e, read))
    return () => {
      events.forEach((e) => room.off(e, read))
    }
  }, [room])

  // Join/leave notices (FR-LIVE-08), kept short and announced to screen readers.
  useEffect(() => {
    const add = (text: string) => setNotices((n) => [...n.slice(-3), text])
    const joined = (p: Participant) => add(`${p.name || 'Someone'} joined`)
    const left = (p: Participant) => add(`${p.name || 'Someone'} left`)
    // Raise hand (owner request 2026-12-11): tell the teacher when a hand goes up.
    const attributes = (changed: Record<string, string>, p: Participant) => {
      if (handRaisedAt(changed) !== null) add(`✋ ${p.name || 'Someone'} raised a hand`)
    }
    room.on(RoomEvent.ParticipantConnected, joined)
    room.on(RoomEvent.ParticipantDisconnected, left)
    room.on(RoomEvent.ParticipantAttributesChanged, attributes)
    return () => {
      room.off(RoomEvent.ParticipantConnected, joined)
      room.off(RoomEvent.ParticipantDisconnected, left)
      room.off(RoomEvent.ParticipantAttributesChanged, attributes)
    }
  }, [room])

  // Audio-first (PRD 18.3): stop receiving video and turn own camera off.
  useEffect(() => {
    const apply = (pub: RemoteTrackPublication) => {
      if (pub.kind === Track.Kind.Video) pub.setSubscribed(!audioOnly)
    }
    room.remoteParticipants.forEach((p) => p.trackPublications.forEach(apply))
    if (audioOnly) void room.localParticipant.setCameraEnabled(false)
    room.on(RoomEvent.TrackPublished, apply)
    return () => {
      room.off(RoomEvent.TrackPublished, apply)
    }
  }, [audioOnly, room])

  const closeConfirm = useCallback(() => setConfirm(null), [])
  const end = useMutation({ mutationFn: () => sessionsApi.end(session.id), onSuccess: () => setConfirm(null) })
  const muteAll = useMutation({ mutationFn: () => sessionsApi.muteAll(session.id), onSuccess: () => setConfirm(null) })
  const remove = useMutation({ mutationFn: (userId: string) => sessionsApi.remove(session.id, userId), onSuccess: () => setConfirm(null) })

  return (
    <>
      <header className="room-header">
        <div>
          <p className="eyebrow">Live class</p>
          <h2>{session.classTitle}</h2>
        </div>
        <span className={`status status-${state}`} aria-live="polite">
          {stateLabels[state] ?? state}
        </span>
      </header>

      {reconnecting && (
        <p className="banner warning" role="status">
          Reconnecting… you'll be back automatically.
        </p>
      )}
      {weakNotice && (
        <p className="banner warning" role="status">
          {weakNotice}{' '}
          <button type="button" className="secondary small" onClick={() => setWeakNotice(null)}>
            OK
          </button>
        </p>
      )}

      <ul className="notices" aria-live="polite">
        {notices.map((n, i) => (
          <li key={i}>{n}</li>
        ))}
      </ul>

      <div className="room-layout">
        <div className="room-main">
          <div className="stage">
            {!audioOnly && cameraTracks.length > 0 ? (
              <VideoStage tracks={cameraTracks} spotlightId={spotlight} />
            ) : (
              <div className="stage-empty">
                <span className="stage-empty-icon" aria-hidden="true">{audioOnly ? '🔊' : '📷'}</span>
                <p>{audioOnly ? 'Audio only: video is off to keep the sound clear.' : 'No cameras are on.'}</p>
                {!audioOnly && <p className="muted">Turn on your camera, or ask a student to. Every video can be shown full screen.</p>}
              </div>
            )}
          </div>

          <div className="controls" role="toolbar" aria-label="Classroom controls">
            <TrackToggle source={Track.Source.Microphone} showIcon disabled={!connected}>
              Mic
            </TrackToggle>
            <TrackToggle source={Track.Source.Camera} showIcon disabled={audioOnly || !connected}>
              {isCameraEnabled ? 'Camera on' : 'Camera'}
            </TrackToggle>
            <CameraSwitch
              track={isCameraEnabled && !audioOnly ? (cameraTrack?.videoTrack as SwitchableCamera | undefined) : undefined}
              disabled={!connected}
              onSwitched={() => setCameraSwitches((n) => n + 1)}
            />
            <button type="button" className="secondary" aria-pressed={audioOnly} disabled={!connected} onClick={() => setAudioOnly(!audioOnly)}>
              {audioOnly ? 'Audio only: on' : 'Audio only: off'}
            </button>
            <span className="controls-spacer" />
            <button type="button" className="secondary" onClick={() => room.disconnect()}>
              Leave (class continues)
            </button>
            {/* The confirmation opens right at this button (owner request 2026-12-11), not at the end of the page. */}
            <ConfirmPopover
              open={confirm?.kind === 'end'}
              title="End the class for everyone?"
              confirmLabel="End class"
              busy={end.isPending}
              onCancel={closeConfirm}
              onConfirm={() => end.mutate()}
              trigger={
                <button type="button" className="danger" disabled={!connected} aria-expanded={confirm?.kind === 'end'} onClick={() => setConfirm({ kind: 'end' })}>
                  End class
                </button>
              }
            >
              <p>All students are disconnected and see “Class ended”.</p>
              {end.error && <p className="error">{errorText(end.error)}</p>}
            </ConfirmPopover>
          </div>
        </div>

        <aside className="participants-panel" aria-label="Participants">
          <ParticipantPanel
            onMuteAll={() => setConfirm({ kind: 'muteAll' })}
            onRemove={(userId, name) => setConfirm({ kind: 'remove', userId, name })}
            sessionId={session.id}
          />
          <RemindersPanel sessionId={session.id} />
          <CommentsPanel sessionId={session.id} />
        </aside>
      </div>

      <ConfirmDialog
        open={confirm?.kind === 'muteAll'}
        title="Mute all students?"
        confirmLabel="Mute all"
        busy={muteAll.isPending}
        onCancel={() => setConfirm(null)}
        onConfirm={() => muteAll.mutate()}
      >
        <p>Each student sees “The teacher muted everyone” and can unmute themselves when asked.</p>
        {muteAll.error && <p className="error">{errorText(muteAll.error)}</p>}
      </ConfirmDialog>
      <ConfirmDialog
        open={confirm?.kind === 'remove'}
        title={`Remove ${confirm?.kind === 'remove' ? confirm.name : ''} from this class?`}
        confirmLabel="Remove"
        danger
        busy={remove.isPending}
        onCancel={() => setConfirm(null)}
        onConfirm={() => confirm?.kind === 'remove' && remove.mutate(confirm.userId)}
      >
        <p>They are disconnected and cannot rejoin this session. They can join the next one.</p>
        {remove.error && <p className="error">{errorText(remove.error)}</p>}
      </ConfirmDialog>
    </>
  )
}

function ParticipantPanel({ sessionId, onMuteAll, onRemove }: { sessionId: string; onMuteAll: () => void; onRemove: (userId: string, name: string) => void }) {
  const participants = useParticipants()
  const { localParticipant } = useLocalParticipant()
  const room = useRoomContext()
  const mute = useMutation({ mutationFn: (userId: string) => sessionsApi.mute(sessionId, userId) })
  const lowerHand = useMutation({ mutationFn: (userId: string) => sessionsApi.lowerHand(sessionId, userId) })
  const highlight = useMutation({ mutationFn: ({ userId, on }: { userId: string; on: boolean }) => sessionsApi.spotlight(sessionId, userId, on) })
  const highlighted = spotlightedId(participants)

  // Hands go up and down as participant attributes; redraw when they change.
  const [, setAttributeChanges] = useState(0)
  useEffect(() => {
    const changed = () => setAttributeChanges((n) => n + 1)
    room.on(RoomEvent.ParticipantAttributesChanged, changed)
    return () => {
      room.off(RoomEvent.ParticipantAttributesChanged, changed)
    }
  }, [room])

  // You first, then raised hands in the order they went up, then everyone else by name.
  const hand = (p: Participant) => handRaisedAt(p.attributes)
  const ordered = [...participants].sort(
    (a, b) =>
      Number(b.isLocal) - Number(a.isLocal) ||
      (hand(a) ?? Infinity) - (hand(b) ?? Infinity) ||
      (a.name ?? '').localeCompare(b.name ?? ''),
  )
  const raised = participants.filter((p) => hand(p) !== null).length
  const error = mute.error ?? lowerHand.error ?? highlight.error

  return (
    <>
      <div className="section-header">
        <h3>
          Participants ({participants.length})
          {raised > 0 && <span className="hand-count"> · ✋ {raised}</span>}
        </h3>
        <button type="button" className="secondary" onClick={onMuteAll} disabled={participants.length <= 1}>
          Mute all
        </button>
      </div>
      {error && (
        <p className="error" role="alert">
          {errorText(error)}
        </p>
      )}
      <ul className="participants">
        {ordered.map((p) => (
          <ParticipantContext.Provider key={p.identity} value={p}>
            <ParticipantRow
              participant={p}
              isSelf={p.identity === localParticipant.identity}
              muting={mute.isPending && mute.variables === p.identity}
              handUpSince={hand(p)}
              lowering={lowerHand.isPending && lowerHand.variables === p.identity}
              onLowerHand={() => lowerHand.mutate(p.identity)}
              highlighted={highlighted === p.identity}
              highlighting={highlight.isPending && highlight.variables?.userId === p.identity}
              onHighlight={() => highlight.mutate({ userId: p.identity, on: highlighted !== p.identity })}
              onMute={() => mute.mutate(p.identity)}
              onRemove={() => onRemove(p.identity, p.name || 'this student')}
            />
          </ParticipantContext.Provider>
        ))}
      </ul>
    </>
  )
}

function ParticipantRow({
  participant,
  isSelf,
  muting,
  handUpSince,
  lowering,
  onLowerHand,
  highlighted,
  highlighting,
  onHighlight,
  onMute,
  onRemove,
}: {
  participant: Participant
  isSelf: boolean
  muting: boolean
  handUpSince: number | null
  lowering: boolean
  onLowerHand: () => void
  highlighted: boolean
  highlighting: boolean
  onHighlight: () => void
  onMute: () => void
  onRemove: () => void
}) {
  const speaking = useIsSpeaking(participant)
  const micOn = participant.isMicrophoneEnabled
  return (
    <li className={[speaking && 'speaking', handUpSince !== null && 'hand-up'].filter(Boolean).join(' ') || undefined}>
      <span className="name">
        {handUpSince !== null && (
          <span className="hand" role="img" aria-label="Hand raised">
            ✋{' '}
          </span>
        )}
        {participant.name || 'Participant'}
        {isSelf ? ' (you)' : ''}
      </span>
      <span className={micOn ? 'ok' : 'error'}>{micOn ? 'Mic on' : 'Mic off'}</span>
      {participant.isCameraEnabled && <span>Camera on</span>}
      <ConnectionQualityIndicator />
      {!isSelf && (
        <span className="row-actions">
          {handUpSince !== null && (
            <button type="button" className="small" onClick={onLowerHand} disabled={lowering}>
              {lowering ? 'Lowering…' : 'Lower hand'}
            </button>
          )}
          <button type="button" className="secondary small" aria-pressed={highlighted} onClick={onHighlight} disabled={highlighting}>
            {highlighted ? 'Stop highlight' : 'Highlight'}
          </button>
          <button type="button" className="secondary small" onClick={onMute} disabled={!micOn || muting}>
            {muting ? 'Muting…' : 'Mute'}
          </button>
          <button type="button" className="secondary small danger-text" onClick={onRemove}>
            Remove
          </button>
        </span>
      )}
    </li>
  )
}
