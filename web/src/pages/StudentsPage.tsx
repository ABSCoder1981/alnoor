import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { errorText } from '../api/client'
import { studentsApi } from '../api/endpoints'
import type { Student } from '../api/types'
import { countryCodes, toInternational } from '../auth/phone'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { QueryState } from '../components/QueryState'
import { config } from '../config'
import { generateTemporaryPassword } from '../format'
import { signInMessage, whatsAppLink } from '../students/whatsapp'

/** A just-created or reset sign-in, shown once. */
type Shown = { name: string; phone: string; password: string }

type Pending =
  | { kind: 'status'; student: Student }
  | { kind: 'reset'; student: Student }
  | null

/** Student management (PRD 11.3 screen 4, 16.3). */
export function StudentsPage() {
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const students = useQuery({ queryKey: ['students', search], queryFn: () => studentsApi.list(search.trim()) })
  const [pending, setPending] = useState<Pending>(null)
  const [editing, setEditing] = useState<Student | null>(null)
  const [shownPassword, setShownPassword] = useState<Shown | null>(null)
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['students'] })

  const setActive = useMutation({
    mutationFn: (s: Student) => studentsApi.setActive(s.id, !s.isActive),
    onSuccess: async () => {
      setPending(null)
      await refresh()
    },
  })
  const reset = useMutation({
    mutationFn: async (s: Student) => {
      const password = generateTemporaryPassword()
      await studentsApi.resetPassword(s.id, password)
      return { name: s.fullName, phone: s.phoneNumber, password }
    },
    onSuccess: (shown) => {
      setPending(null)
      setShownPassword(shown)
      void refresh()
    },
  })

  return (
    <>
      <AddStudentCard onCreated={(shown) => { setShownPassword(shown); void refresh() }} />

      {shownPassword && <TemporaryPasswordDialog {...shownPassword} onDone={() => setShownPassword(null)} />}

      <section className="card">
        <h2>Students</h2>
        <label>
          Search by name or phone
          <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} maxLength={100} />
        </label>
        <QueryState
          isLoading={students.isLoading}
          error={students.error}
          onRetry={() => void students.refetch()}
          isEmpty={students.data?.length === 0}
          empty={<p className="muted">{search ? 'No students match.' : 'No students yet.'}</p>}
        >
          <ul className="list">
            {students.data?.map((s) => (
              <li key={s.id} className="list-row">
                {editing?.id === s.id ? (
                  <EditStudentForm student={s} onDone={() => { setEditing(null); void refresh() }} />
                ) : (
                  <>
                    <div>
                      <span className="strong">{s.fullName}</span> {!s.isActive && <span className="badge">Deactivated</span>}
                      {s.mustChangePassword && <span className="badge">Temporary password</span>}
                      <div className="muted">
                        {s.phoneNumber} · {s.classCount ?? 0} class{s.classCount === 1 ? '' : 'es'}
                      </div>
                    </div>
                    <div className="actions">
                      <Link className="button secondary" to={`/students/${s.id}/lessons`}>Lessons</Link>
                      <Link className="button secondary" to={`/students/${s.id}/attendance`}>Attendance</Link>
                      <button type="button" className="secondary" onClick={() => setEditing(s)}>
                        Edit
                      </button>
                      <button type="button" className="secondary" onClick={() => setPending({ kind: 'reset', student: s })}>
                        Reset password
                      </button>
                      <button type="button" className={s.isActive ? 'secondary danger-text' : 'secondary'} onClick={() => setPending({ kind: 'status', student: s })}>
                        {s.isActive ? 'Deactivate' : 'Activate'}
                      </button>
                    </div>
                  </>
                )}
              </li>
            ))}
          </ul>
        </QueryState>
      </section>

      <ConfirmDialog
        open={pending?.kind === 'status'}
        title={pending?.student.isActive ? `Deactivate ${pending.student.fullName}?` : `Activate ${pending?.student.fullName ?? ''}?`}
        confirmLabel={pending?.student.isActive ? 'Deactivate' : 'Activate'}
        danger={pending?.student.isActive}
        busy={setActive.isPending}
        onCancel={() => setPending(null)}
        onConfirm={() => pending && setActive.mutate(pending.student)}
      >
        <p>
          {pending?.student.isActive
            ? 'They are signed out everywhere, cannot sign in or join classes, and are removed from any live class.'
            : 'They can sign in and join their classes again.'}
        </p>
        {setActive.error && <p className="error">{errorText(setActive.error)}</p>}
      </ConfirmDialog>

      <ConfirmDialog
        open={pending?.kind === 'reset'}
        title={`Reset the password of ${pending?.student.fullName ?? ''}?`}
        confirmLabel="Reset password"
        busy={reset.isPending}
        onCancel={() => setPending(null)}
        onConfirm={() => pending && reset.mutate(pending.student)}
      >
        <p>A new temporary password is created and shown to you next, ready to send on WhatsApp. They are signed out everywhere.</p>
        {reset.error && <p className="error">{errorText(reset.error)}</p>}
      </ConfirmDialog>
    </>
  )
}

/**
 * A modal, so it is visible wherever the teacher has scrolled to (it used to be a card at the top of the page, out of
 * sight when resetting a student further down). The password cannot be shown again, so only Done closes it, not Escape.
 */
function TemporaryPasswordDialog({ name, phone, password, onDone }: Shown & { onDone: () => void }) {
  const ref = useRef<HTMLDialogElement>(null)
  const [copyResult, setCopyResult] = useState<string | null>(null)

  useEffect(() => {
    const dialog = ref.current
    if (!dialog || dialog.open) return
    // Browsers let a repeated Escape/Back close a dialog even when onCancel prevents it; closedby="none" does not.
    dialog.setAttribute('closedby', 'none')
    if (typeof dialog.showModal === 'function') dialog.showModal()
    else dialog.setAttribute('open', '') // Test environments without showModal.
  }, [])

  async function copy() {
    try {
      await navigator.clipboard.writeText(password)
      setCopyResult('Password copied.')
    } catch {
      setCopyResult('Could not copy. Write the password down or send it on WhatsApp.')
    }
  }

  const message = signInMessage(name, phone, password, `${config.apiBaseUrl}/api/app/download`)
  return (
    <dialog ref={ref} className="dialog" aria-labelledby="temp-password-title" onCancel={(e) => e.preventDefault()} onClose={onDone}>
      <h2 id="temp-password-title">Temporary password for {name}</h2>
      <p className="temp-password">{password}</p>
      <p>Share it privately with the student or their parent. It is shown only now.</p>
      <p className="muted" role="status">{copyResult}</p>
      <div className="dialog-actions">
        <a className="button" href={whatsAppLink(phone, message)} target="_blank" rel="noreferrer noopener">
          Send on WhatsApp
        </a>
        <button type="button" className="secondary" onClick={() => void copy()}>
          Copy password
        </button>
        <button type="button" className="secondary" onClick={onDone}>
          Done
        </button>
      </div>
    </dialog>
  )
}

function AddStudentCard({ onCreated }: { onCreated: (shown: Shown) => void }) {
  const [name, setName] = useState('')
  const [countryCode, setCountryCode] = useState<string>(countryCodes[0].code)
  const [number, setNumber] = useState('')
  const [error, setError] = useState<string | null>(null)
  const create = useMutation({
    mutationFn: async () => {
      const password = generateTemporaryPassword()
      const phone = toInternational(countryCode, number)
      await studentsApi.create(name.trim(), phone, password)
      return { name: name.trim(), phone, password }
    },
    onSuccess: (shown) => {
      setName('')
      setNumber('')
      onCreated(shown)
    },
    onError: (e) => setError(errorText(e)),
  })

  function handleSubmit(event: FormEvent) {
    event.preventDefault()
    if (name.trim().length < 2) return setError('Enter the student’s full name (at least 2 characters).')
    if (!toInternational(countryCode, number)) return setError('Enter the student’s phone number.')
    setError(null)
    create.mutate()
  }

  return (
    <section className="card">
      <h2>Add student</h2>
      <form className="form" onSubmit={handleSubmit} noValidate>
        <label>
          Full name
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} autoComplete="off" />
        </label>
        <div className="phone-row">
          <label>
            Country
            <select value={countryCode} onChange={(e) => setCountryCode(e.target.value)}>
              {countryCodes.map((c) => (
                <option key={c.code} value={c.code}>
                  {c.label}
                </option>
              ))}
            </select>
          </label>
          <label>
            Phone number (their own; used to sign in)
            <input type="tel" value={number} onChange={(e) => setNumber(e.target.value)} maxLength={20} autoComplete="off" />
          </label>
        </div>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" disabled={create.isPending}>
          {create.isPending ? 'Adding…' : 'Add student'}
        </button>
      </form>
    </section>
  )
}

function EditStudentForm({ student, onDone }: { student: Student; onDone: () => void }) {
  const [name, setName] = useState(student.fullName)
  const [phone, setPhone] = useState(student.phoneNumber)
  const save = useMutation({ mutationFn: () => studentsApi.update(student.id, name.trim(), phone.trim()), onSuccess: onDone })

  return (
    <form
      className="form inline-form"
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate()
      }}
    >
      <label>
        Full name
        <input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} />
      </label>
      <label>
        Phone (with country code)
        <input type="tel" value={phone} onChange={(e) => setPhone(e.target.value)} maxLength={30} />
      </label>
      {save.error && (
        <p className="error" role="alert">
          {errorText(save.error)}
        </p>
      )}
      <div className="actions">
        <button type="submit" disabled={save.isPending}>
          {save.isPending ? 'Saving…' : 'Save'}
        </button>
        <button type="button" className="secondary" onClick={onDone}>
          Cancel
        </button>
      </div>
    </form>
  )
}
