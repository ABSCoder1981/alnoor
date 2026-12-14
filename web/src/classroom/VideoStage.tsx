import { ParticipantTile, type TrackReferenceOrPlaceholder } from '@livekit/components-react'
import { useEffect, useRef, useState } from 'react'

/**
 * The class's camera videos as a responsive grid. Every tile, the teacher's own included, has a Full screen button
 * that shows that one video on the whole screen (browser Fullscreen API); Esc or the button returns.
 * Which tile is full screen always follows the browser's own fullscreenchange event, so the buttons stay right
 * however full screen was entered or left (button, Esc, F11, the tile disappearing).
 */
export function VideoStage({ tracks, spotlightId = null }: { tracks: TrackReferenceOrPlaceholder[]; spotlightId?: string | null }) {
  const [fullscreenKey, setFullscreenKey] = useState<string | null>(null)

  useEffect(() => {
    const onChange = () => {
      const element = document.fullscreenElement
      setFullscreenKey(element instanceof HTMLElement && element.dataset.tileKey ? element.dataset.tileKey : null)
    }
    document.addEventListener('fullscreenchange', onChange)
    return () => document.removeEventListener('fullscreenchange', onChange)
  }, [])

  // The highlighted student comes first and takes the full width (owner request 2026-12-14). Without their camera on
  // there is nothing to enlarge, so the grid stays as it is.
  const spotlit = tracks.some((t) => t.participant.identity === spotlightId)
  const ordered = spotlit ? [...tracks].sort((a, b) => Number(b.participant.identity === spotlightId) - Number(a.participant.identity === spotlightId)) : tracks

  return (
    <div className="video-grid" data-count={Math.min(tracks.length, 9)} data-spotlight={spotlit || undefined} data-lk-theme="default">
      {ordered.map((track) => {
        const key = `${track.participant.identity}:${track.source}`
        return (
          <VideoTile
            key={key}
            tileKey={key}
            track={track}
            isFullscreen={fullscreenKey === key}
            isSpotlight={spotlit && track.participant.identity === spotlightId}
          />
        )
      })}
    </div>
  )
}

function VideoTile({ tileKey, track, isFullscreen, isSpotlight }: { tileKey: string; track: TrackReferenceOrPlaceholder; isFullscreen: boolean; isSpotlight: boolean }) {
  const tile = useRef<HTMLDivElement>(null)
  const name = `${track.participant.name || 'Participant'}${track.participant.isLocal ? ' (you)' : ''}`
  const canFullscreen = typeof document !== 'undefined' && document.fullscreenEnabled !== false

  function toggle() {
    // A refused request (e.g. not allowed here) leaves the tile in the grid; there is nothing else to undo.
    const request = isFullscreen ? document.exitFullscreen() : tile.current?.requestFullscreen()
    void request?.catch(() => {})
  }

  return (
    <div ref={tile} data-tile-key={tileKey} className={`video-tile${isFullscreen ? ' is-fullscreen' : ''}${isSpotlight ? ' is-spotlight' : ''}`}>
      <ParticipantTile trackRef={track} />
      {canFullscreen && (
        <button
          type="button"
          className="tile-fullscreen"
          aria-pressed={isFullscreen}
          aria-label={isFullscreen ? `Exit full screen (${name})` : `Full screen: ${name}`}
          title={isFullscreen ? 'Exit full screen (Esc)' : 'Full screen'}
          onClick={toggle}
        >
          <span aria-hidden="true">{isFullscreen ? '✕' : '⛶'}</span>
          <span className="tile-fullscreen-text">{isFullscreen ? 'Exit full screen' : 'Full screen'}</span>
        </button>
      )}
    </div>
  )
}
