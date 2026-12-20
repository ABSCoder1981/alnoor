import { request } from './client'
import type {
  ClassAttendanceItem,
  ClassSummary,
  Comment,
  LessonNote,
  EnrolledStudent,
  JoinInfo,
  Paged,
  Reminders,
  SaveClass,
  Session,
  SessionAttendance,
  Student,
  StudentAttendanceItem,
  Usage,
} from './types'

const id = (value: string) => encodeURIComponent(value)

export const classesApi = {
  list: (includeInactive = false) => request<ClassSummary[]>(`/api/classes?includeInactive=${includeInactive}`),
  get: (classId: string) => request<ClassSummary>(`/api/classes/${id(classId)}`),
  setNextLesson: (classId: string, text: string) => request<ClassSummary>(`/api/classes/${id(classId)}/next-lesson`, { method: 'PUT', body: { text } }),
  create: (body: SaveClass) => request<ClassSummary>('/api/classes', { method: 'POST', body }),
  update: (classId: string, body: SaveClass) => request<ClassSummary>(`/api/classes/${id(classId)}`, { method: 'PUT', body }),
  setCaller: (classId: string, studentId: string | null) =>
    request<ClassSummary>(`/api/classes/${id(classId)}/caller`, { method: 'PUT', body: { studentId } }),
  enroll: (classId: string, studentIds: string[]) =>
    request<EnrolledStudent[]>(`/api/classes/${id(classId)}/students`, { method: 'POST', body: { studentIds } }),
  unenroll: (classId: string, studentId: string) =>
    request<void>(`/api/classes/${id(classId)}/students/${id(studentId)}`, { method: 'DELETE' }),
}

export const studentsApi = {
  get: (studentId: string) => request<Student>(`/api/students/${id(studentId)}`),
  list: (search = '') => request<Student[]>(`/api/students${search ? `?search=${encodeURIComponent(search)}` : ''}`),
  create: (fullName: string, phoneNumber: string, temporaryPassword: string) =>
    request<Student>('/api/auth/register', { method: 'POST', body: { fullName, phoneNumber, temporaryPassword } }),
  update: (studentId: string, fullName: string, phoneNumber: string) =>
    request<Student>(`/api/students/${id(studentId)}`, { method: 'PUT', body: { fullName, phoneNumber } }),
  setActive: (studentId: string, isActive: boolean) =>
    request<Student>(`/api/students/${id(studentId)}/status`, { method: 'PUT', body: { isActive } }),
  resetPassword: (studentId: string, temporaryPassword: string) =>
    request<void>(`/api/students/${id(studentId)}/reset-password`, { method: 'POST', body: { temporaryPassword } }),
}

export const lessonsApi = {
  list: (studentId: string) => request<LessonNote[]>(`/api/students/${id(studentId)}/lessons`),
  add: (studentId: string, note: Pick<LessonNote, 'surah' | 'ayahFrom' | 'ayahTo' | 'remarks'>) =>
    request<LessonNote>(`/api/students/${id(studentId)}/lessons`, { method: 'POST', body: note }),
  remove: (studentId: string, noteId: string) => request<void>(`/api/students/${id(studentId)}/lessons/${id(noteId)}`, { method: 'DELETE' }),
}

export const sessionsApi = {
  start: (classId: string) => request<Session>(`/api/classes/${id(classId)}/sessions`, { method: 'POST' }),
  get: (sessionId: string) => request<Session>(`/api/sessions/${id(sessionId)}`),
  join: (sessionId: string) => request<JoinInfo>(`/api/sessions/${id(sessionId)}/join`, { method: 'POST' }),
  end: (sessionId: string) => request<Session>(`/api/sessions/${id(sessionId)}/end`, { method: 'POST' }),
  mute: (sessionId: string, userId: string) =>
    request<void>(`/api/sessions/${id(sessionId)}/participants/${id(userId)}/mute`, { method: 'POST' }),
  muteAll: (sessionId: string) =>
    request<{ mutedCount: number }>(`/api/sessions/${id(sessionId)}/participants/mute-all`, { method: 'POST' }),
  remove: (sessionId: string, userId: string) =>
    request<void>(`/api/sessions/${id(sessionId)}/participants/${id(userId)}/remove`, { method: 'POST', body: {} }),
  // Raise hand and comments (owner request 2026-12-11). The server checks them and tells the room.
  comments: (sessionId: string) => request<Comment[]>(`/api/sessions/${id(sessionId)}/comments`),
  postComment: (sessionId: string, text: string) =>
    request<Comment>(`/api/sessions/${id(sessionId)}/comments`, { method: 'POST', body: { text } }),
  // Reminder calls (FR-NTF-03): ring only. Without a student: everyone who may be rung now.
  reminders: (sessionId: string) => request<Reminders>(`/api/sessions/${id(sessionId)}/reminders`),
  ring: (sessionId: string, studentId: string | null) =>
    request<{ rung: number; reminders: Reminders }>(`/api/sessions/${id(sessionId)}/reminders`, { method: 'POST', body: { studentId } }),
  spotlight: (sessionId: string, userId: string, on: boolean) =>
    request<void>(`/api/sessions/${id(sessionId)}/participants/${id(userId)}/spotlight`, { method: 'POST', body: { on } }),
  lowerHand: (sessionId: string, userId: string) =>
    request<void>(`/api/sessions/${id(sessionId)}/participants/${id(userId)}/lower-hand`, { method: 'POST' }),
}

export const attendanceApi = {
  session: (sessionId: string) => request<SessionAttendance>(`/api/sessions/${id(sessionId)}/attendance`),
  forClass: (classId: string, page = 1, pageSize = 20) =>
    request<Paged<ClassAttendanceItem>>(`/api/classes/${id(classId)}/attendance?page=${page}&pageSize=${pageSize}`),
  forStudent: (studentId: string, page = 1, pageSize = 20) =>
    request<Paged<StudentAttendanceItem>>(`/api/students/${id(studentId)}/attendance?page=${page}&pageSize=${pageSize}`),
}

export const usageApi = {
  current: () => request<Usage>('/api/usage/current'),
}
