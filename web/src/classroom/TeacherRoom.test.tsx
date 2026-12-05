import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import { ConnectionState } from 'livekit-client'
import type { ReactNode } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Session } from '../api/types'
import { TeacherRoom } from './TeacherRoom'

// LiveKit is replaced by fakes: these tests are about our component, not the SDK.
const live = vi.hoisted(() => ({ micOn: false }))
vi.mock('@livekit/components-react', () => {
  const room = {
    localParticipant: { on: () => {}, off: () => {}, isCameraEnabled: false, setCameraEnabled: async () => {} },
    remoteParticipants: new Map(),
    on: () => {},
    off: () => {},
    disconnect: () => {},
  }
  const Pass = ({ children }: { children?: ReactNode }) => <>{children}</>
  return {
    useRoomContext: () => room,
    useConnectionState: () => ConnectionState.Connected,
    useLocalParticipant: () => ({ isMicrophoneEnabled: live.micOn, isCameraEnabled: false, localParticipant: { identity: 'teacher' } }),
    useParticipants: () => [],
    useTracks: () => [],
    useIsSpeaking: () => false,
    TrackToggle: ({ children }: { children?: ReactNode }) => <button type="button">{children}</button>,
    GridLayout: Pass,
    ParticipantTile: () => null,
    ConnectionQualityIndicator: () => null,
    ParticipantContext: { Provider: Pass },
  }
})

const session = { id: 's1', classId: 'c1', classTitle: 'Tajweed basics', status: 'Live' } as unknown as Session

function renderRoom() {
  const client = new QueryClient()
  // As ClassroomPage passes it: a new arrow on every render that returns the assigned value.
  const mic = { current: false }
  const ui = () => (
    <QueryClientProvider client={client}>
      <TeacherRoom session={session} onMicChange={(on) => (mic.current = on)} />
    </QueryClientProvider>
  )
  const result = render(ui())
  return { mic, rerender: () => result.rerender(ui()) }
}

describe('TeacherRoom', () => {
  afterEach(() => {
    live.micOn = false
  })

  it('keeps showing the classroom when the microphone turns on and off (regression: blank page after Join)', () => {
    const { mic, rerender } = renderRoom()
    live.micOn = true // The SDK publishes the mic once connected.
    expect(() => rerender()).not.toThrow()
    expect(mic.current).toBe(true)
    live.micOn = false
    expect(() => rerender()).not.toThrow()
    expect(mic.current).toBe(false)
    expect(screen.getByRole('heading', { name: 'Tajweed basics' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'End class' })).toBeTruthy()
  })
})
