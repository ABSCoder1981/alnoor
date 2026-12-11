import { useConnectionState, useRoomContext } from '@livekit/components-react'
import { ConnectionState, RoomEvent } from 'livekit-client'
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { errorText } from '../api/client'
import { sessionsApi } from '../api/endpoints'
import type { Comment } from '../api/types'
import { formatTime } from '../format'
import { COMMENT_TOPIC, MAX_COMMENT_LENGTH, mergeComments, parseComment } from './comments'

/**
 * Comments of the live class (owner request 2026-12-11), for everyone in it. Sent through our API (checked, length and
 * rate limited); new ones arrive from the room. Loaded again after a reconnect. Not kept after the class.
 */
export function CommentsPanel({ sessionId }: { sessionId: string }) {
  const room = useRoomContext()
  const myUserId = room.localParticipant.identity // The identity is our user id.
  const state = useConnectionState()
  const [comments, setComments] = useState<Comment[]>([])
  const [text, setText] = useState('')
  const [sending, setSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const listRef = useRef<HTMLOListElement>(null)
  const add = useCallback((incoming: Comment[]) => setComments((current) => mergeComments(current, incoming)), [])

  useEffect(() => {
    if (state !== ConnectionState.Connected) return
    let cancelled = false
    sessionsApi
      .comments(sessionId)
      .then((list) => !cancelled && add(list))
      .catch((e: unknown) => !cancelled && setError(`Comments could not be loaded: ${errorText(e)}`))
    return () => {
      cancelled = true
    }
  }, [state, sessionId, add])

  useEffect(() => {
    const decoder = new TextDecoder()
    const onData = (payload: Uint8Array, _participant?: unknown, _kind?: unknown, topic?: string) => {
      if (topic !== COMMENT_TOPIC) return
      const comment = parseComment(decoder.decode(payload))
      if (comment) add([comment])
    }
    room.on(RoomEvent.DataReceived, onData)
    return () => {
      room.off(RoomEvent.DataReceived, onData)
    }
  }, [room, add])

  // Keep the newest comment in view.
  useEffect(() => {
    const list = listRef.current
    if (list) list.scrollTop = list.scrollHeight
  }, [comments.length])

  async function send(event: FormEvent) {
    event.preventDefault()
    const value = text.trim()
    if (!value || sending) return
    setSending(true)
    setError(null)
    try {
      add([await sessionsApi.postComment(sessionId, value)])
      setText('')
    } catch (e) {
      setError(errorText(e))
    } finally {
      setSending(false)
    }
  }

  return (
    <section className="comments" aria-label="Comments">
      <h3>Comments</h3>
      {comments.length === 0 ? (
        <p className="muted">No comments yet. Students can write here too.</p>
      ) : (
        <ol className="comment-list" ref={listRef} aria-live="polite">
          {comments.map((c) => (
            <li key={c.id} className={c.userId === myUserId ? 'mine' : undefined}>
              <span className="comment-meta">
                <strong>{c.userId === myUserId ? 'You' : c.name}</strong>
                {c.role === 'Teacher' && c.userId !== myUserId && <span className="badge">Teacher</span>}
                <time dateTime={c.sentAt}>{formatTime(c.sentAt)}</time>
              </span>
              <span className="comment-text">{c.text}</span>
            </li>
          ))}
        </ol>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <form className="comment-form" onSubmit={send}>
        <label className="visually-hidden" htmlFor="comment-input">
          Write a comment
        </label>
        <input
          id="comment-input"
          value={text}
          onChange={(e) => setText(e.target.value)}
          maxLength={MAX_COMMENT_LENGTH}
          placeholder="Write a comment…"
          autoComplete="off"
          disabled={state !== ConnectionState.Connected}
        />
        <button type="submit" disabled={!text.trim() || sending || state !== ConnectionState.Connected}>
          {sending ? 'Sending…' : 'Send'}
        </button>
      </form>
    </section>
  )
}
