import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { errorText } from '../api/client'
import { lessonsApi, studentsApi } from '../api/endpoints'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { QueryState } from '../components/QueryState'
import { formatDateTime } from '../format'
import { lessonTitle, surahNames } from './surahs'

/** Lesson progress of one student (owner request 2026-12-14): the teacher adds notes; the student sees them in the app. */
export function LessonsPage() {
  const { studentId = '' } = useParams()
  const queryClient = useQueryClient()
  const student = useQuery({ queryKey: ['student', studentId], queryFn: () => studentsApi.get(studentId) })
  const notes = useQuery({ queryKey: ['lessons', studentId], queryFn: () => lessonsApi.list(studentId) })
  const [surah, setSurah] = useState('1')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [remarks, setRemarks] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [deleting, setDeleting] = useState<string | null>(null)
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['lessons', studentId] })

  const add = useMutation({
    mutationFn: () =>
      lessonsApi.add(studentId, { surah: Number(surah), ayahFrom: from ? Number(from) : null, ayahTo: to ? Number(to) : null, remarks: remarks.trim() || null }),
    onSuccess: async () => {
      setFrom('')
      setTo('')
      setRemarks('')
      await refresh()
    },
    onError: (e) => setError(errorText(e)),
  })
  const remove = useMutation({
    mutationFn: (noteId: string) => lessonsApi.remove(studentId, noteId),
    onSuccess: async () => {
      setDeleting(null)
      await refresh()
    },
  })

  function handleSubmit(event: FormEvent) {
    event.preventDefault()
    const first = from ? Number(from) : null
    const last = to ? Number(to) : null
    const bad = (n: number | null) => n !== null && (!Number.isInteger(n) || n < 1 || n > 286)
    if (bad(first) || bad(last)) return setError('Ayah numbers must be between 1 and 286.')
    if (last !== null && (first === null || last < first)) return setError('The last ayah must be the same as or after the first ayah.')
    setError(null)
    add.mutate()
  }

  return (
    <>
      <section className="card">
        <div className="section-header">
          <h2>Lessons{student.data ? ` – ${student.data.fullName}` : ''}</h2>
          <Link className="button secondary small" to="/students">
            Back to students
          </Link>
        </div>
        <form className="form" onSubmit={handleSubmit} noValidate>
          <label>
            Surah
            <select value={surah} onChange={(e) => setSurah(e.target.value)}>
              {surahNames.map((name, i) => (
                <option key={name} value={i + 1}>
                  {i + 1}. {name}
                </option>
              ))}
            </select>
          </label>
          <div className="row-2">
            <label>
              From ayah (optional)
              <input inputMode="numeric" value={from} onChange={(e) => setFrom(e.target.value.replace(/\D/g, '').slice(0, 3))} />
            </label>
            <label>
              To ayah (optional)
              <input inputMode="numeric" value={to} onChange={(e) => setTo(e.target.value.replace(/\D/g, '').slice(0, 3))} />
            </label>
          </div>
          <label>
            Remarks (optional)
            <textarea rows={2} maxLength={500} value={remarks} onChange={(e) => setRemarks(e.target.value)} />
          </label>
          {error && (
            <p className="error" role="alert">
              {error}
            </p>
          )}
          <button type="submit" disabled={add.isPending}>
            {add.isPending ? 'Saving…' : 'Add note'}
          </button>
        </form>
      </section>

      <section className="card">
        <h2>Past notes</h2>
        <QueryState
          isLoading={notes.isLoading}
          error={notes.error}
          onRetry={() => void notes.refetch()}
          isEmpty={notes.data?.length === 0}
          empty={<p className="muted">No notes yet.</p>}
        >
          <ul className="list">
            {notes.data?.map((n) => (
              <li key={n.id} className="list-row">
                <div>
                  <span className="strong">{lessonTitle(n.surah, n.ayahFrom, n.ayahTo)}</span>
                  {n.remarks && <div>{n.remarks}</div>}
                  <div className="muted">
                    {formatDateTime(n.createdAt)} · {n.teacherName}
                  </div>
                </div>
                <button type="button" className="secondary danger-text" onClick={() => setDeleting(n.id)}>
                  Delete
                </button>
              </li>
            ))}
          </ul>
        </QueryState>
      </section>

      <ConfirmDialog
        open={deleting !== null}
        title="Delete this note?"
        confirmLabel="Delete"
        danger
        busy={remove.isPending}
        onCancel={() => setDeleting(null)}
        onConfirm={() => deleting && remove.mutate(deleting)}
      >
        <p>The student will no longer see it. This cannot be undone.</p>
        {remove.error && <p className="error">{errorText(remove.error)}</p>}
      </ConfirmDialog>
    </>
  )
}
