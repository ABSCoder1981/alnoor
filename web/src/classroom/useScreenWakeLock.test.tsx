import { cleanup, render } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useScreenWakeLock } from './useScreenWakeLock'

function Probe({ active }: { active: boolean }) {
  useScreenWakeLock(active)
  return null
}

function fakeSentinel() {
  const sentinel = { released: false, release: vi.fn(async () => void (sentinel.released = true)) }
  return sentinel
}

describe('useScreenWakeLock', () => {
  let request: ReturnType<typeof vi.fn>
  let sentinels: ReturnType<typeof fakeSentinel>[]
  let visibility: DocumentVisibilityState

  beforeEach(() => {
    sentinels = []
    visibility = 'visible'
    request = vi.fn(async () => {
      const s = fakeSentinel()
      sentinels.push(s)
      return s
    })
    Object.defineProperty(navigator, 'wakeLock', { value: { request }, configurable: true })
    Object.defineProperty(document, 'visibilityState', { get: () => visibility, configurable: true })
  })

  afterEach(() => {
    cleanup()
    Reflect.deleteProperty(navigator, 'wakeLock')
    Reflect.deleteProperty(document, 'visibilityState')
  })

  const flush = () => new Promise((r) => setTimeout(r, 0))

  it('keeps the screen on during the class and lets it go afterwards', async () => {
    const { rerender, unmount } = render(<Probe active />)
    await flush()
    expect(request).toHaveBeenCalledWith('screen')

    rerender(<Probe active={false} />)
    await flush()
    expect(sentinels[0].release).toHaveBeenCalled()
    unmount()
  })

  it('does nothing before the class is connected', async () => {
    render(<Probe active={false} />)
    await flush()
    expect(request).not.toHaveBeenCalled()
  })

  it('takes the lock again when the page is shown again (the browser drops it when hidden)', async () => {
    render(<Probe active />)
    await flush()
    sentinels[0].released = true // The browser released it when the phone switched apps.

    visibility = 'visible'
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()

    expect(request).toHaveBeenCalledTimes(2)
  })

  it('works without the API (older browsers keep their normal timeout)', async () => {
    Reflect.deleteProperty(navigator, 'wakeLock')
    expect(() => render(<Probe active />)).not.toThrow()
    await flush()
  })

  it('ignores a refusal (e.g. battery saver)', async () => {
    request.mockRejectedValueOnce(new Error('NotAllowedError'))
    render(<Probe active />)
    await flush()
    expect(request).toHaveBeenCalledTimes(1)
  })
})
