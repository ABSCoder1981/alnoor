package com.alnoor.app.data.api

import kotlinx.serialization.Serializable

// Response and request shapes of the ALNoor API (PRD 16).

@Serializable
data class ScheduleEntry(val dayOfWeek: Int, val startTimeLocal: String, val durationMinutes: Int)

@Serializable
data class TeacherRef(val id: String, val fullName: String)

@Serializable
data class EnrolledStudent(val id: String, val fullName: String, val enrollmentStatus: String)

@Serializable
data class ClassSummary(
    val id: String,
    val title: String,
    val description: String? = null,
    /** Homework note shown on the class card (owner request 2026-12-14). */
    val nextLesson: String? = null,
    val timeZoneId: String,
    val defaultDurationMinutes: Int,
    val isActive: Boolean,
    val schedule: List<ScheduleEntry> = emptyList(),
    val nextOccurrences: List<String> = emptyList(),
    val studentCount: Int = 0,
    val liveSessionId: String? = null,
    val teacher: TeacherRef,
    val students: List<EnrolledStudent>? = null,
    /** The student who may ring the teacher to start the class (teacher only). */
    val callerStudentId: String? = null,
    /** Only for that student, while the class is not live. */
    val teacherCall: TeacherCall? = null,
)

/**
 * "Remind teacher" (PRD FR-NTF-04). [state] is Ready, NotNow, ClassHeld, NoPhone, LimitReached, Wait or TeacherBusy; the
 * server decides it and checks it again at every ring.
 */
@Serializable
data class TeacherCall(val state: String, val timesRung: Int = 0, val waitSeconds: Int = 0) {
    val canRing: Boolean get() = state == "Ready"
}

@Serializable
data class SaveClassRequest(
    val title: String,
    val description: String?,
    val timeZoneId: String,
    val defaultDurationMinutes: Int,
    val schedule: List<ScheduleEntry>,
    val isActive: Boolean? = null,
)

@Serializable
data class EnrollRequest(val studentIds: List<String>)

@Serializable
data class Student(
    val id: String,
    val fullName: String,
    val phoneNumber: String,
    val isActive: Boolean,
    val mustChangePassword: Boolean = false,
    val classCount: Int = 0,
)

@Serializable
data class RegisterStudentRequest(val fullName: String, val phoneNumber: String, val temporaryPassword: String)

@Serializable
data class UpdateStudentRequest(val fullName: String, val phoneNumber: String)

@Serializable
data class StudentStatusRequest(val isActive: Boolean)

@Serializable
data class ResetPasswordRequest(val temporaryPassword: String)

/** Where this phone can be called when a class starts. */
@Serializable
data class PushDeviceRequest(val token: String)

@Serializable
data class Session(
    val id: String,
    val classId: String,
    val classTitle: String,
    val status: String,
    val startedAt: String,
    val endedAt: String? = null,
    val endReason: String? = null,
) {
    val isLive: Boolean get() = status == "Live"
}

@Serializable
data class JoinInfo(
    val livekitUrl: String,
    val token: String,
    val expiresAt: String,
    val role: String,
    val roomName: String,
    val identity: String,
)

@Serializable
data class MuteAllResponse(val mutedCount: Int)

@Serializable
class EmptyBody

/** PRD 16.6. Durations in seconds; times in UTC. */
@Serializable
data class AttendanceRecord(
    val studentId: String,
    val fullName: String,
    val status: String,
    val firstJoinedAt: String? = null,
    val lastLeftAt: String? = null,
    val durationSeconds: Int,
    val connectionCount: Int,
    val isConnected: Boolean = false,
) {
    val isPresent: Boolean get() = status == "Present"
}

@Serializable
data class SessionAttendance(val session: Session, val records: List<AttendanceRecord>)

@Serializable
data class ClassAttendanceItem(
    val sessionId: String,
    val startedAt: String,
    val endedAt: String? = null,
    val status: String,
    val endReason: String? = null,
    val presentCount: Int,
    val absentCount: Int,
)

@Serializable
data class StudentAttendanceItem(
    val sessionId: String,
    val classId: String,
    val classTitle: String,
    val startedAt: String,
    val endedAt: String? = null,
    val status: String,
    val durationSeconds: Int,
) {
    val isPresent: Boolean get() = status == "Present"
}

@Serializable
data class Paged<T>(val items: List<T>, val page: Int, val pageSize: Int, val totalCount: Int)

/** A comment in a live class (owner request 2026-12-11); the server keeps them only while the class is live. */
@Serializable
data class ClassComment(val id: String, val userId: String, val name: String, val role: String, val text: String, val sentAt: String) {
    val fromTeacher: Boolean get() = role == "Teacher"
}

@Serializable
data class PostCommentRequest(val text: String)

@Serializable
data class HandRequest(val raised: Boolean)

/** A teacher's note on a student's lesson (owner request 2026-12-14). */
@Serializable
data class LessonNote(
    val id: String,
    val surah: Int,
    val ayahFrom: Int? = null,
    val ayahTo: Int? = null,
    val remarks: String? = null,
    val teacherName: String,
    val createdAt: String,
)

@Serializable
data class SaveLessonNoteRequest(val surah: Int, val ayahFrom: Int?, val ayahTo: Int?, val remarks: String?)

@Serializable
data class NextLessonRequest(val text: String)

@Serializable
data class ClassCallerRequest(val studentId: String?)

/** A student who is not in the live class; [state] is Ready, Wait, LimitReached or NoPhone (PRD FR-NTF-03). */
@Serializable
data class MissingStudent(val id: String, val name: String, val state: String, val timesRung: Int = 0, val waitSeconds: Int = 0) {
    val canRing: Boolean get() = state == "Ready"
}

@Serializable
data class ReminderEvent(val studentName: String, val rungBy: String, val rungAt: String)

@Serializable
data class Reminders(val missing: List<MissingStudent>, val history: List<ReminderEvent>? = null)

/** One student, or everyone who may be rung now when null. */
@Serializable
data class RingRequest(val studentId: String?)

@Serializable
data class RingResponse(val rung: Int, val reminders: Reminders)

@Serializable
data class SpotlightRequest(val on: Boolean)
