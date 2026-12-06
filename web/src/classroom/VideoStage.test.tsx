import type { TrackReferenceOrPlaceholder } from '@livekit/components-react'
import { act, cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { VideoStage } from './VideoStage'

vi.mock('@livekit/components-react', () => ({
  ParticipantTile: ({ trackRef }: { trackRef: TrackReferenceOrPlaceholder }) => <div data-testid="tile">{trackRef.participant.name}</div>,
}))

const track = (identity: string, name: string, isLocal = false) =>
  ({ participant: { identity, name, isLocal }, source: 'camera' }) as unknown as TrackReferenceOrPlaceholder

// jsdom has no Fullscreen API: a small stand-in that behaves like a browser.
let fullscreenElement: Element | null = null
const enterFullscreen = (element: Element) => {
  fullscreenElement = element
  document.dispatchEvent(new Event('fullscreenchange'))
}

describe('VideoStage', () => {
  beforeEach(() => {
    fullscreenElement = null
    Object.defineProperty(document, 'fullscreenEnabled', { configurable: true, value: true })
    Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => fullscreenElement })
    document.exitFullscreen = vi.fn(async () => {
      fullscreenElement = null
      document.dispatchEvent(new Event('fullscreenchange'))
    })
    Element.prototype.requestFullscreen = vi.fn(async function (this: Element) {
      enterFullscreen(this)
    })
  })
  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
  })

  it('offers full screen for every video, the teacher’s own included', () => {
    render(<VideoStage tracks={[track('t', 'Teacher', true), track('s1', 'Aisha')]} />)
    expect(screen.getByRole('button', { name: 'Full screen: Teacher (you)' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Full screen: Aisha' })).toBeTruthy()
  })

  it('shows the chosen video full screen and returns on the same button', async () => {
    const user = userEvent.setup()
    render(<VideoStage tracks={[track('t', 'Teacher', true), track('s1', 'Aisha')]} />)

    await user.click(screen.getByRole('button', { name: 'Full screen: Aisha' }))
    expect(Element.prototype.requestFullscreen).toHaveBeenCalledTimes(1)
    expect(fullscreenElement?.textContent).toContain('Aisha')
    const exit = screen.getByRole('button', { name: 'Exit full screen (Aisha)' })
    expect(exit.getAttribute('aria-pressed')).toBe('true')

    await user.click(exit)
    expect(document.exitFullscreen).toHaveBeenCalledTimes(1)
    expect(screen.getByRole('button', { name: 'Full screen: Aisha' })).toBeTruthy()
  })

  it('resets the button when the browser leaves full screen (Esc)', async () => {
    const user = userEvent.setup()
    render(<VideoStage tracks={[track('s1', 'Aisha')]} />)
    await user.click(screen.getByRole('button', { name: 'Full screen: Aisha' }))

    act(() => {
      fullscreenElement = null // Esc: the browser exits on its own.
      document.dispatchEvent(new Event('fullscreenchange'))
    })
    expect(screen.getByRole('button', { name: 'Full screen: Aisha' }).getAttribute('aria-pressed')).toBe('false')
  })

  it('stays in the grid when the browser refuses full screen', async () => {
    Element.prototype.requestFullscreen = vi.fn(async () => Promise.reject(new Error('denied')))
    const user = userEvent.setup()
    render(<VideoStage tracks={[track('s1', 'Aisha')]} />)
    await user.click(screen.getByRole('button', { name: 'Full screen: Aisha' }))
    expect(screen.getByRole('button', { name: 'Full screen: Aisha' }).getAttribute('aria-pressed')).toBe('false')
  })
})
