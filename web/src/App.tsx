import { lazy, Suspense } from 'react'
import { Navigate, NavLink, Route, Routes, useLocation } from 'react-router'
import { useAuth } from './auth/useAuth'
import { ErrorBoundary } from './components/ErrorBoundary'
import { SessionAttendancePage, StudentAttendancePage } from './pages/AttendancePages'
import { ChangePasswordPage } from './pages/ChangePasswordPage'
import { ClassDetailPage, ClassListPage, NewClassPage } from './pages/ClassPages'
import { DashboardPage } from './pages/DashboardPage'
import { StudentsPage } from './pages/StudentsPage'
import { LessonsPage } from './lessons/LessonsPage'
import { LoginPage } from './pages/LoginPage'

// Phase 2 proof of concept. import.meta.env.DEV is false in production builds, so this code is not bundled there.
// The classroom (and the LiveKit SDK) loads only when a class is opened, keeping the dashboard light.
const ClassroomPage = lazy(() => import('./classroom/ClassroomPage').then((m) => ({ default: m.ClassroomPage })))

const LiveKitPoc = import.meta.env.DEV ? lazy(() => import('./poc/LiveKitPoc')) : null

function App() {
  const { state, logout } = useAuth()
  const location = useLocation()

  if (state.status === 'loading') {
    return (
      <main className="shell">
        <p aria-live="polite">Loading…</p>
      </main>
    )
  }

  if (state.status === 'signedOut') {
    return <LoginPage notice={state.notice} />
  }

  const { user } = state
  return (
    <main className="shell">
      <header className="app-header">
        <div className="brand">
          <img className="brand-mark" src="/logo.png" alt="" width={48} height={48} />
          <div>
            <h1>ALNoor</h1>
            <p className="subtitle">Signed in as {user.fullName}</p>
          </div>
        </div>
        <nav aria-label="Main" className="main-nav">
          <NavLink to="/" end>
            Home
          </NavLink>
          <NavLink to="/classes">Classes</NavLink>
          <NavLink to="/students">Students</NavLink>
          <NavLink to="/account/password">Password</NavLink>
          {LiveKitPoc && <NavLink to="/dev/livekit">LiveKit test</NavLink>}
        </nav>
        <button type="button" className="secondary small sign-out" onClick={() => void logout()}>
          Sign out
        </button>
      </header>

      {/* A temporary password does not force a change (owner decision 2026-12-11). */}
      <ErrorBoundary resetKey={location.pathname}>
          <Routes>
            <Route path="/" element={<DashboardPage />} />
            <Route path="/classes" element={<ClassListPage />} />
            <Route path="/classes/new" element={<NewClassPage />} />
            <Route path="/classes/:classId" element={<ClassDetailPage />} />
            <Route path="/students" element={<StudentsPage />} />
            <Route path="/students/:studentId/lessons" element={<LessonsPage />} />
            <Route path="/students/:studentId/attendance" element={<StudentAttendancePage />} />
            <Route path="/sessions/:sessionId/attendance" element={<SessionAttendancePage />} />
            <Route
              path="/classroom/:sessionId"
              element={
                <Suspense fallback={<p aria-live="polite">Loading classroom…</p>}>
                  <ClassroomPage />
                </Suspense>
              }
            />
            <Route path="/account/password" element={<ChangePasswordPage />} />
            {LiveKitPoc && (
              <Route
                path="/dev/livekit"
                element={
                  <Suspense fallback={<p>Loading test room…</p>}>
                    <LiveKitPoc />
                  </Suspense>
                }
              />
            )}
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </ErrorBoundary>
    </main>
  )
}

export default App
