import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { errorText } from '../api/client'
import { sessionsApi } from '../api/endpoints'
import type { MissingStudent } from '../api/types'
import { formatTime } from '../format'

const note = (s: MissingStudent): string => {
  const times = s.timesRung > 0 ? `Rung ${s.timesRung} of 3 times` : ''
  switch (s.state) {
    case 'NoPhone':
      return 'Phone cannot be rung: the student must open the app and sign in'
    case 'LimitReached':
      return 'Rung 3 times, no more in this class'
    case 'Wait':
      return [times, `can ring again in ${Math.ceil(s.waitSeconds / 60)} min`].filter(Boolean).join(', ')
    default:
      return times
  }
}

/** Students missing from the live class, with a reminder ring for their phones (PRD FR-NTF-03). It only rings: no talking. */
export function RemindersPanel({ sessionId }: { sessionId: string }) {
  const client = useQueryClient()
  const key = ['reminders', sessionId]
  const reminders = useQuery({ queryKey: key, queryFn: () => sessionsApi.reminders(sessionId), refetchInterval: 15_000 })
  const ring = useMutation({
    mutationFn: (studentId: string | null) => sessionsApi.ring(sessionId, studentId),
    onSuccess: (result) => client.setQueryData(key, result.reminders),
    onError: () => client.invalidateQueries({ queryKey: key }),
  })
  const missing = reminders.data?.missing ?? []
  const history = reminders.data?.history ?? []
  const ready = missing.filter((s) => s.state === 'Ready').length
  const error = ring.error ?? reminders.error

  return (
    <section className="reminders" aria-label="Missing students">
      <div className="section-header">
        <h3>Not in class ({missing.length})</h3>
        {missing.length > 1 && (
          <button type="button" className="secondary" disabled={ready === 0 || ring.isPending} onClick={() => ring.mutate(null)}>
            Ring all
          </button>
        )}
      </div>
      {error && (
        <p className="error" role="alert">
          {errorText(error)}
        </p>
      )}
      {reminders.isLoading && <p className="muted">Loading…</p>}
      {reminders.data && missing.length === 0 && <p className="muted">Everyone is in the class.</p>}
      <p className="visually-hidden" role="status">
        {ring.data ? (ring.data.rung === 1 ? '1 phone is being rung.' : `${ring.data.rung} phones are being rung.`) : ''}
      </p>
      <ul className="list">
        {missing.map((s) => (
          <li key={s.id} className="list-row">
            <span>
              {s.name}
              {note(s) && <small className="muted"> {note(s)}</small>}
            </span>
            <button type="button" className="small" aria-label={`Ring ${s.name}`} disabled={s.state !== 'Ready' || ring.isPending} onClick={() => ring.mutate(s.id)}>
              Ring
            </button>
          </li>
        ))}
      </ul>
      {history.length > 0 && (
        <details>
          <summary>Who rang ({history.length})</summary>
          <ul>
            {history.map((h, i) => (
              <li key={i}>
                {formatTime(h.rungAt)} · {h.rungBy} rang {h.studentName}
              </li>
            ))}
          </ul>
        </details>
      )}
    </section>
  )
}
