import '@livekit/components-styles'
import { LiveKitRoom, RoomAudioRenderer } from '@livekit/components-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { DisconnectReason } from 'livekit-client'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { errorText } from '../api/client'
import { sessionsApi } from '../api/endpoints'
import type { JoinInfo } from '../api/types'
import { ApiError } from '../auth/authApi'
import { NoticeDialog } from '../components/NoticeDialog'
import { QueryState } from '../components/QueryState'
import { buildRoomOptions, defaultAudioSettings } from './audioSettings'
import { DeviceCheck, type DeviceChoice } from './DeviceCheck'
import { disconnectOutcome, finalJoinErrors, nextRejoinDelay } from './recovery'
import { TeacherRoom } from './TeacherRoom'

type Phase =
  | { kind: 'check' }
  | { kind: 'live'; join: JoinInfo; devices: DeviceChoice; micOn: boolean }
  | { kind: 'rejoining'; devices: DeviceChoice; micOn: boolean; attempt: number; since: number }
  | { kind: 'failed'; devices: DeviceChoice; micOn: boolean }
  | { kind: 'ended'; message: string; popup?: boolean } // popup: the class ended while we were in it.
  | { kind: 'left' }

/** Teacher live classroom (PRD 11.3 screens 5–7) with the recovery states of PRD 20.1. */
export function ClassroomPage() {
  const { sessionId = '' } = useParams()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const session = useQuery({ queryKey: ['session', sessionId], queryFn: () => sessionsApi.get(sessionId) })
  const [phase, setPhase] = useState<Phase>({ kind: 'check' })
  const micOn = useRef(true) // Teacher joins with the mic on (PRD C5); a rejoin restores what it was.

  const join = useMutation({ mutationFn: () => sessionsApi.join(sessionId) })

  const roomOptions = useMemo(() => {
    // Audio settings: PRD 18.2 starting values until docs/audio-decisions.md records tested defaults.
    const options = buildRoomOptions(defaultAudioSettings)
    if (phase.kind === 'live' && phase.devices.speakerId) {
      options.audioOutput = { deviceId: phase.devices.speakerId }
    }
    return options
  }, [phase])

  // App-level rejoin after the SDK gave up (PRD 20.2): wait, check the session, get a new token, connect again.
  useEffect(() => {
    if (phase.kind !== 'rejoining') return
    // Attempt 0 always has a delay; later attempts are only scheduled when one is left (see the catch below).
    const delay = nextRejoinDelay(phase.attempt, phase.since, Date.now()) ?? 0
    let cancelled = false
    const timer = setTimeout(() => {
      void (async () => {
        try {
          const current = await sessionsApi.get(sessionId)
          if (cancelled) return
          if (current.status !== 'Live') {
            queryClient.setQueryData(['session', sessionId], current)
            setPhase({ kind: 'ended', message: 'The class has ended.', popup: true })
            return
          }
          const info = await sessionsApi.join(sessionId)
          if (!cancelled) setPhase({ kind: 'live', join: info, devices: phase.devices, micOn: phase.micOn })
        } catch (error) {
          if (cancelled) return
          if (error instanceof ApiError && finalJoinErrors.has(error.code)) setPhase({ kind: 'ended', message: errorText(error) })
          else if (nextRejoinDelay(phase.attempt + 1, phase.since, Date.now()) === null) setPhase({ kind: 'failed', devices: phase.devices, micOn: phase.micOn })
          else setPhase({ ...phase, attempt: phase.attempt + 1 })
        }
      })()
    }, delay)
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [phase, queryClient, sessionId])

  function onDisconnected(reason?: DisconnectReason) {
    void queryClient.invalidateQueries({ queryKey: ['classes'] })
    const outcome = disconnectOutcome(reason)
    if (outcome.kind === 'ended') setPhase({ kind: 'ended', message: outcome.message, popup: outcome.classEnded })
    else if (outcome.kind === 'left') setPhase({ kind: 'left' })
    else if (phase.kind === 'live') setPhase({ kind: 'rejoining', devices: phase.devices, micOn: micOn.current, attempt: 0, since: Date.now() })
  }

  function onConnectError() {
    if (phase.kind === 'live') setPhase({ kind: 'rejoining', devices: phase.devices, micOn: micOn.current, attempt: 0, since: Date.now() })
  }

  return (
    <QueryState isLoading={session.isLoading} error={session.error} onRetry={() => void session.refetch()}>
      {session.data &&
        (session.data.status === 'Ended' || phase.kind === 'ended' ? (
          <section className="card" role="status">
            <h2>Class ended</h2>
            <p>{phase.kind === 'ended' ? phase.message : 'This class has ended.'}</p>
            <div className="actions">
              <Link className="button" to={`/sessions/${sessionId}/attendance`}>
                See attendance
              </Link>
              <Link className="button secondary" to={`/classes/${session.data.classId}`}>Back to class</Link>
            </div>
            {/* Owner request 2026-12-08: a pop-up with an End button when the class ends. */}
            <NoticeDialog
              open={phase.kind === 'ended' && phase.popup === true}
              title="Class ended"
              buttonLabel="End"
              onClose={() => void navigate(`/classes/${session.data?.classId ?? ''}`)}
            >
              <p>The class has ended.</p>
            </NoticeDialog>
          </section>
        ) : phase.kind === 'left' ? (
          <section className="card" role="status">
            <h2>You left the class</h2>
            <p>The class is still running for your students. It ends by itself if you stay away for 10 minutes.</p>
            <div className="actions">
              <button type="button" onClick={() => setPhase({ kind: 'check' })}>
                Rejoin
              </button>
              <Link className="button secondary" to={`/classes/${session.data.classId}`}>Back to class</Link>
            </div>
          </section>
        ) : phase.kind === 'rejoining' ? (
          <section className="card" role="status" aria-live="polite">
            <h2>Reconnecting…</h2>
            <p>The connection dropped. Getting you back into the class automatically (attempt {phase.attempt + 1} of 5).</p>
          </section>
        ) : phase.kind === 'failed' ? (
          <section className="card" role="alert">
            <h2>Couldn't connect</h2>
            <p>Check your internet connection, then try again. The class keeps running for your students.</p>
            <div className="actions">
              <button type="button" onClick={() => setPhase({ kind: 'rejoining', devices: phase.devices, micOn: phase.micOn, attempt: 0, since: Date.now() })}>
                Retry
              </button>
              <Link className="button secondary" to={`/classes/${session.data.classId}`}>Back to class</Link>
            </div>
          </section>
        ) : phase.kind === 'check' ? (
          <>
            <DeviceCheck
              title={session.data.classTitle}
              joining={join.isPending}
              onJoin={(devices) =>
                join.mutate(undefined, {
                  onSuccess: (info) => {
                    micOn.current = true
                    setPhase({ kind: 'live', join: info, devices, micOn: true })
                  },
                })
              }
            />
            {join.error && (
              <p className="error" role="alert">
                {errorText(join.error)}
              </p>
            )}
          </>
        ) : (
          <section className="room">
            <LiveKitRoom
              key={phase.join.token} // A rejoin is a new connection.
              serverUrl={phase.join.livekitUrl}
              token={phase.join.token}
              connect
              options={roomOptions}
              // Mic on at first join (PRD C5) and as it was after a rejoin; camera always off after a rejoin (PRD 20.3).
              audio={phase.micOn ? (phase.devices.microphoneId ? { deviceId: phase.devices.microphoneId } : true) : false}
              video={false}
              onDisconnected={onDisconnected}
              onError={onConnectError}
            >
              <TeacherRoom session={session.data} onMicChange={(on) => (micOn.current = on)} />
              <RoomAudioRenderer />
            </LiveKitRoom>
          </section>
        ))}
    </QueryState>
  )
}
