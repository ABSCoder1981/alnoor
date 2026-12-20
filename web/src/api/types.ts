// Response shapes of the ALNoor API (PRD 16).

export interface ScheduleEntry {
  dayOfWeek: number // 0 = Sunday … 6 = Saturday
  startTimeLocal: string // HH:mm in the class time zone
  durationMinutes: number
}

export interface EnrolledStudent {
  id: string
  fullName: string
  enrollmentStatus: 'Active' | 'Removed'
}

export interface ClassSummary {
  id: string
  title: string
  description: string | null
  /** Homework note shown on the class card. */
  nextLesson: string | null
  timeZoneId: string
  defaultDurationMinutes: number
  isActive: boolean
  schedule: ScheduleEntry[]
  nextOccurrences: string[]
  studentCount: number
  liveSessionId: string | null
  teacher: { id: string; fullName: string }
  students: EnrolledStudent[] | null
  /** The student who may ring missing classmates (teacher only). */
  helperStudentId?: string | null
}

export interface SaveClass {
  title: string
  description: string | null
  timeZoneId: string
  defaultDurationMinutes: number
  schedule: ScheduleEntry[]
  isActive?: boolean
}

export interface Student {
  id: string
  fullName: string
  phoneNumber: string
  isActive: boolean
  mustChangePassword: boolean
  classCount?: number
}

export interface Session {
  id: string
  classId: string
  classTitle: string
  status: 'Live' | 'Ended'
  startedAt: string
  endedAt: string | null
  endReason: 'Teacher' | 'Timeout' | 'System' | null
}

/** A teacher's note on a student's lesson. */
export interface LessonNote {
  id: string
  surah: number
  ayahFrom: number | null
  ayahTo: number | null
  remarks: string | null
  teacherName: string
  createdAt: string
}

/** A comment in a live class (owner request 2026-12-11). Kept by the server only while the class is live. */
export interface Comment {
  id: string
  userId: string
  name: string
  role: 'Teacher' | 'Student'
  text: string
  sentAt: string
}

/** A student who is not in the live class, and whether their phone may be rung now. */
export interface MissingStudent {
  id: string
  name: string
  state: 'Ready' | 'Wait' | 'LimitReached' | 'NoPhone'
  timesRung: number
  waitSeconds: number
}

export interface Reminders {
  missing: MissingStudent[]
  /** Who rang whom in this class, newest first (teacher only). */
  history: { studentName: string; rungBy: string; rungAt: string }[] | null
}

export interface JoinInfo {
  livekitUrl: string
  token: string
  expiresAt: string
  role: 'Teacher' | 'Student'
  roomName: string
  identity: string
}

export type AttendanceStatus = 'Present' | 'Absent'

export interface AttendanceRecord {
  studentId: string
  fullName: string
  status: AttendanceStatus
  firstJoinedAt: string | null
  lastLeftAt: string | null
  durationSeconds: number
  connectionCount: number
  isConnected: boolean
}

export interface SessionAttendance {
  session: Session
  records: AttendanceRecord[]
}

export interface ClassAttendanceItem {
  sessionId: string
  startedAt: string
  endedAt: string | null
  status: 'Live' | 'Ended'
  endReason: 'Teacher' | 'Timeout' | 'System' | null
  presentCount: number
  absentCount: number
}

export interface StudentAttendanceItem {
  sessionId: string
  classId: string
  classTitle: string
  startedAt: string
  endedAt: string | null
  status: AttendanceStatus
  durationSeconds: number
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

/** LiveKit participant-minutes this month (PRD 14.8). alertPercent: 60, 80 or 95 once reached. */
export interface Usage {
  month: string
  usedMinutes: number
  allowanceMinutes: number
  percent: number
  alertPercent: number | null
}
