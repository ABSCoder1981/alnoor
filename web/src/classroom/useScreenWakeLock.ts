import { useEffect } from 'react'

/**
 * Keeps the screen on while `active` (owner request 2026-12-08: the phone's screen must not turn off during a class).
 * Uses the Screen Wake Lock API. The browser drops the lock whenever the page is hidden, so it is taken again when the
 * page is visible again. Browsers without the API simply keep their normal screen timeout.
 */
export function useScreenWakeLock(active: boolean) {
  useEffect(() => {
    const wakeLock = typeof navigator !== 'undefined' ? navigator.wakeLock : undefined
    if (!active || !wakeLock) return

    let lock: WakeLockSentinel | null = null
    let stopped = false

    const request = () => {
      if (document.visibilityState !== 'visible' || (lock && !lock.released)) return
      wakeLock
        .request('screen')
        .then((sentinel) => {
          if (stopped) void sentinel.release().catch(() => undefined)
          else lock = sentinel
        })
        // Refused (e.g. battery saver): the class works the same, only the screen may dim.
        .catch(() => undefined)
    }

    request()
    document.addEventListener('visibilitychange', request)
    return () => {
      stopped = true
      document.removeEventListener('visibilitychange', request)
      void lock?.release().catch(() => undefined)
      lock = null
    }
  }, [active])
}
