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
    val timeZoneId: String,
    val defaultDurationMinutes: Int,
    val isActive: Boolean,
    val schedule: List<ScheduleEntry> = emptyList(),
    val nextOccurrences: List<String> = emptyList(),
    val studentCount: Int = 0,
    val liveSessionId: String? = null,
    val teacher: TeacherRef,
    val students: List<EnrolledStudent>? = null,
)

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
