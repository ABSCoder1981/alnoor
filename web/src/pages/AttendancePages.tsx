import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { attendanceApi, usageApi } from '../api/endpoints'
import type { ClassAttendanceItem } from '../api/types'
import { QueryState } from '../components/QueryState'
import { formatDateTime, formatDuration } from '../format'

const endReasons = { Teacher: 'Ended by teacher', Timeout: 'Ended automatically (teacher away)', System: 'Ended by the system' } as const

/** Per-session attendance (FR-ATT-04): every enrolled student, present or absent. Refreshes while the class is live. */
export function SessionAttendancePage() {
  const { sessionId = '' } = useParams()
  const attendance = useQuery({
    queryKey: ['attendance', 'session', sessionId],
    queryFn: () => attendanceApi.session(sessionId),
    refetchInterval: (query) => (query.state.data?.session.status === 'Live' ? 15_000 : false),
  })
  const data = attendance.data

  return (
    <section className="card">
      <QueryState isLoading={attendance.isLoading} error={attendance.error} onRetry={() => void attendance.refetch()}>
        {data && (
          <>
            <div className="section-header">
              <h2>Attendance – {data.session.classTitle}</h2>
              <Link className="button secondary small" to={`/classes/${data.session.classId}`}>Back to class</Link>
            </div>
            <p className="muted">
              {formatDateTime(data.session.startedAt)}
              {data.session.endedAt ? ` – ${formatDateTime(data.session.endedAt)}` : ' · live now (updates every 15 s)'}
              {data.session.endReason && ` · ${endReasons[data.session.endReason]}`}
            </p>
            <p>
              {data.records.filter((r) => r.status === 'Present').length} present, {data.records.filter((r) => r.status === 'Absent').length} absent.
              <span className="muted"> Present means at least 1 minute in class; short reconnections count as present.</span>
            </p>
            {data.records.length === 0 ? (
              <p className="muted">No students are enrolled in this class.</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th scope="col">Student</th>
                      <th scope="col">Status</th>
                      <th scope="col">Time in class</th>
                      <th scope="col">First joined</th>
                      <th scope="col">Last left</th>
                      <th scope="col">Reconnects</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.records.map((r) => (
                      <tr key={r.studentId}>
                        <td>
                          <Link to={`/students/${r.studentId}/attendance`}>{r.fullName}</Link>
                        </td>
                        <td className={r.status === 'Present' ? 'present' : 'absent'}>
                          {r.status}
                          {r.isConnected && ' (in class now)'}
                        </td>
                        <td>{r.connectionCount === 0 ? '–' : formatDuration(r.durationSeconds)}</td>
                        <td>{r.firstJoinedAt ? formatDateTime(r.firstJoinedAt) : '–'}</td>
                        <td>{r.lastLeftAt ? formatDateTime(r.lastLeftAt) : r.isConnected ? 'still in class' : '–'}</td>
                        <td>{Math.max(0, r.connectionCount - 1)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </QueryState>
    </section>
  )
}

/** Past sessions of a class with present/absent counts (shown on the class page). */
export function ClassAttendanceSection({ classId }: { classId: string }) {
  const [page, setPage] = useState(1)
  const history = useQuery({ queryKey: ['attendance', 'class', classId, page], queryFn: () => attendanceApi.forClass(classId, page, 10) })
  const pages = history.data ? Math.max(1, Math.ceil(history.data.totalCount / history.data.pageSize)) : 1

  return (
    <section className="card">
      <h3>Past classes and attendance</h3>
      <QueryState
        isLoading={history.isLoading}
        error={history.error}
        onRetry={() => void history.refetch()}
        isEmpty={history.data?.totalCount === 0}
        empty={<p className="muted">No classes held yet. Attendance appears here after the first class.</p>}
      >
        <ul className="list">
          {history.data?.items.map((s: ClassAttendanceItem) => (
            <li key={s.sessionId} className="list-row">
              <div>
                <Link to={`/sessions/${s.sessionId}/attendance`} className="strong">
                  {formatDateTime(s.startedAt)}
                </Link>
                {s.status === 'Live' && <span className="badge live">Live</span>}
                <div className="muted">
                  {s.presentCount} present · {s.absentCount} absent
                  {s.endReason === 'Timeout' && ' · ended automatically'}
                </div>
              </div>
            </li>
          ))}
        </ul>
        {pages > 1 && (
          <div className="actions">
            <button type="button" className="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>
              Newer
            </button>
            <span className="muted">
              Page {page} of {pages}
            </span>
            <button type="button" className="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>
              Older
            </button>
          </div>
        )}
      </QueryState>
    </section>
  )
}

/** One student's attendance across the teacher's classes (FR-ATT-04). */
export function StudentAttendancePage() {
  const { studentId = '' } = useParams()
  const [page, setPage] = useState(1)
  const history = useQuery({ queryKey: ['attendance', 'student', studentId, page], queryFn: () => attendanceApi.forStudent(studentId, page, 20) })
  const pages = history.data ? Math.max(1, Math.ceil(history.data.totalCount / history.data.pageSize)) : 1
  const present = history.data?.items.filter((i) => i.status === 'Present').length ?? 0

  return (
    <section className="card">
      <div className="section-header">
        <h2>Student attendance</h2>
        <Link className="button secondary small" to="/students">Back to students</Link>
      </div>
      <QueryState
        isLoading={history.isLoading}
        error={history.error}
        onRetry={() => void history.refetch()}
        isEmpty={history.data?.totalCount === 0}
        empty={<p className="muted">No finished classes for this student yet.</p>}
      >
        {history.data && (
          <>
            <p>
              {present} of {history.data.items.length} classes attended on this page ({history.data.totalCount} in total).
            </p>
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th scope="col">Date</th>
                    <th scope="col">Class</th>
                    <th scope="col">Status</th>
                    <th scope="col">Time in class</th>
                  </tr>
                </thead>
                <tbody>
                  {history.data.items.map((i) => (
                    <tr key={i.sessionId}>
                      <td>
                        <Link to={`/sessions/${i.sessionId}/attendance`}>{formatDateTime(i.startedAt)}</Link>
                      </td>
                      <td>{i.classTitle}</td>
                      <td className={i.status === 'Present' ? 'present' : 'absent'}>{i.status}</td>
                      <td>{i.durationSeconds > 0 ? formatDuration(i.durationSeconds) : '–'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {pages > 1 && (
              <div className="actions">
                <button type="button" className="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>
                  Newer
                </button>
                <span className="muted">
                  Page {page} of {pages}
                </span>
                <button type="button" className="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>
                  Older
                </button>
              </div>
            )}
          </>
        )}
      </QueryState>
    </section>
  )
}

/** "LiveKit usage this month" (PRD 14.8). From 80 % the owner must decide: upgrade the plan or reduce use. */
export function UsageCard() {
  const usage = useQuery({ queryKey: ['usage'], queryFn: usageApi.current, refetchInterval: 5 * 60_000 })
  const u = usage.data
  if (usage.isLoading || usage.error || !u) return null // Not essential on the dashboard; never blocks it.

  const level = u.percent >= 80 ? 'danger' : u.percent >= 60 ? 'warning' : null
  return (
    <section className={`card${level ? ` banner ${level}` : ''}`} aria-live="polite">
      <h3>Audio/video minutes this month</h3>
      <p>
        {u.usedMinutes.toLocaleString()} of {u.allowanceMinutes.toLocaleString()} participant-minutes used ({u.percent}%).
        <span className="muted"> One person in class for one minute = 1 participant-minute. Resets on the 1st.</span>
      </p>
      <progress max={100} value={Math.min(100, u.percent)} aria-label="Minutes used this month" />
      {u.percent >= 100 ? (
        <p role="alert">
          <strong>The free minutes are used up.</strong> New joins fail until the 1st unless the LiveKit plan is upgraded.
        </p>
      ) : u.percent >= 80 ? (
        <p role="alert">
          <strong>Decision needed:</strong> upgrade the LiveKit plan (Ship, about USD 50/month), or use less for the rest of the month (shorter classes, video
          off). At 100% new joins fail until the 1st.
        </p>
      ) : u.percent >= 60 ? (
        <p>More than half of this month's free minutes are used. Keep an eye on it.</p>
      ) : null}
    </section>
  )
}
