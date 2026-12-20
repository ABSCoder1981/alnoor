package com.alnoor.app.livekit

import com.alnoor.app.data.api.SpotlightRequest
import android.app.Application
import android.content.Context
import android.media.AudioManager
import com.alnoor.app.data.api.AlNoorApi
import com.alnoor.app.data.api.ClassComment
import com.alnoor.app.data.api.HandRequest
import com.alnoor.app.data.api.PostCommentRequest
import com.alnoor.app.data.api.JoinInfo
import com.alnoor.app.data.api.Reminders
import com.alnoor.app.data.api.RingRequest
import com.alnoor.app.data.api.RingResponse
import com.alnoor.app.data.auth.ApiException
import io.livekit.android.LiveKit
import io.livekit.android.events.RoomEvent
import io.livekit.android.events.collect
import io.livekit.android.room.Room
import io.livekit.android.room.participant.ConnectionQuality
import io.livekit.android.room.participant.Participant
import io.livekit.android.room.track.CameraPosition
import io.livekit.android.room.track.LocalVideoTrack
import io.livekit.android.room.track.RemoteTrackPublication
import io.livekit.android.room.track.Track
import io.livekit.android.room.track.VideoTrack
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

data class RoomParticipant(
    val userId: String,
    val name: String,
    val isLocal: Boolean,
    val isTeacher: Boolean,
    val micOn: Boolean,
    val cameraOn: Boolean,
    /** Your own front camera is shown mirrored; everyone else (and your back camera) is not. */
    val mirrored: Boolean = false,
    val speaking: Boolean,
    val quality: ConnectionQuality,
    val video: VideoTrack?,
    /** When the hand went up (ms), or null (owner request 2026-12-11). */
    val handRaisedAt: Long? = null,
    /** Shown large for everyone by the teacher (owner request 2026-12-14). */
    val highlighted: Boolean = false,
)

/**
 * PRD 20.1: Joining = CONNECTING; Reconnecting = the SDK recovering by itself; Rejoining = the app getting a new
 * token and connecting again after the SDK gave up; Failed = could not get back in (Retry offered).
 */
enum class ClassroomStatus { Idle, Joining, Connected, Reconnecting, Rejoining, Failed, Ended }

/** Why the class screen closed (PRD 11.2 screen 12: "Class ended", with a different message on removal). */
enum class EndReason { ClassEnded, Removed, Left, Duplicate, Failed }

/** One-off messages for the user (FR-LIVE-05/05a, PRD 20.4). */
enum class ClassroomNotice { MutedByTeacher, MutedEveryone, CallEnded, ChosenAsHelper }

/** Weak-connection messages (PRD 18.3). */
enum class WeakNotice { AudioOnly, SuggestCameraOff, CameraOff }

data class ClassroomState(
    val status: ClassroomStatus = ClassroomStatus.Idle,
    val sessionId: String? = null,
    val classTitle: String = "",
    val isTeacher: Boolean = false,
    /** May ring missing students: the teacher, or the class helper (PRD FR-NTF-03). The server checks every ring. */
    val canRemind: Boolean = false,
    val participants: List<RoomParticipant> = emptyList(),
    val micOn: Boolean = false,
    val cameraOn: Boolean = false,
    /** Which camera is used when the camera is on. Front at the start of each class. */
    val cameraPosition: CameraPosition = CameraPosition.FRONT,
    /** The device has a front and a back camera, so the switch is offered. */
    val canSwitchCamera: Boolean = false,
    val audioOnly: Boolean = false,
    val notice: ClassroomNotice? = null,
    val endReason: EndReason? = null,
    val error: ApiException? = null,
    val joinedAtMillis: Long? = null,
    val endedAtMillis: Long? = null,
    val rejoinAttempt: Int = 0,
    val weakNotice: WeakNotice? = null,
    val pausedForCall: Boolean = false,
    /** Our own hand is raised (students). */
    val handRaised: Boolean = false,
    /** Comments of this class, oldest first (owner request 2026-12-11). */
    val comments: List<ClassComment> = emptyList(),
    /** Comments from others that arrived while the comments were not on screen. */
    val unreadComments: Int = 0,
    /** Teacher: name of the student who just raised a hand, shown until dismissed. */
    val handNotice: String? = null,
)

/**
 * Owns the LiveKit room for the whole class (PRD 12.3): it lives in the application, not in a screen, so rotating
 * or leaving the screen does not drop the call. [ClassroomService] keeps the process in the foreground.
 */
class ClassroomManager(private val app: Application, private val api: AlNoorApi) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val json = Json { ignoreUnknownKeys = true }
    private val audioManager = app.getSystemService(Context.AUDIO_SERVICE) as AudioManager
    private var room: Room? = null
    private var eventsJob: Job? = null
    private var rejoinJob: Job? = null
    private var tickerJob: Job? = null
    private var selfMuting = false

    /** The teacher muted us and we have not unmuted since: a rejoin must not turn the mic back on (PRD 20.3 rule 4). */
    private var mutedByTeacher = false
    private var lastMicOn = false
    private var poorSince: Long? = null
    private var switchedThisPeriod = false
    private var commentsVisible = false

    private val _state = MutableStateFlow(ClassroomState())
    val state: StateFlow<ClassroomState> = _state.asStateFlow()

    val currentRoom: Room? get() = room

    /** The foreground service runs while this is true, including while rejoining (so the mic may be used again). */
    val isActive: Boolean
        get() = _state.value.status in setOf(ClassroomStatus.Joining, ClassroomStatus.Connected, ClassroomStatus.Reconnecting, ClassroomStatus.Rejoining)

    /** Joins via our API (all checks happen there), then connects to LiveKit. Teacher joins with mic on; students muted (C5). */
    suspend fun join(sessionId: String, classTitle: String) {
        if (isActive && _state.value.sessionId == sessionId) return
        if (isActive) leave()
        _state.value = ClassroomState(
            status = ClassroomStatus.Joining,
            sessionId = sessionId,
            classTitle = classTitle,
            canSwitchCamera = CameraSwitch.deviceHasFrontAndBack(app),
        )

        val info = try {
            api.require { join(sessionId) }
        } catch (e: ApiException) {
            _state.update { it.copy(status = ClassroomStatus.Ended, endReason = EndReason.Failed, error = e) }
            return
        }

        mutedByTeacher = false
        val micOn = info.role == "Teacher"
        if (!connect(info, micOn)) startRejoin(micOn) // Network trouble on the first connect: same recovery as later.
    }

    /** Connects a new room. The camera always starts off, also after a rejoin (PRD 20.3 rule 4). */
    private suspend fun connect(info: JoinInfo, micOn: Boolean): Boolean {
        val newRoom = LiveKit.create(app, AudioTestSettings().toRoomOptions())
        room = newRoom
        // After a rejoin the camera is off (rule 4), but turning it on again uses the camera the user chose.
        newRoom.videoTrackCaptureDefaults = newRoom.videoTrackCaptureDefaults.copy(position = _state.value.cameraPosition)
        _state.update { it.copy(isTeacher = info.role == "Teacher", canRemind = info.canRemind) }
        eventsJob = scope.launch { newRoom.events.collect { onEvent(newRoom, it) } }
        return try {
            newRoom.connect(info.livekitUrl, info.token)
            if (micOn) newRoom.localParticipant.setMicrophoneEnabled(true)
            poorSince = null
            switchedThisPeriod = false
            _state.update {
                it.copy(
                    status = ClassroomStatus.Connected,
                    joinedAtMillis = it.joinedAtMillis ?: System.currentTimeMillis(),
                    rejoinAttempt = 0,
                    error = null,
                )
            }
            applyAudioOnly(newRoom)
            startTicker(newRoom)
            refresh(newRoom) // Participant list rebuilt from the room, not from old state (rule 5).
            loadComments()
            true
        } catch (_: Exception) {
            release()
            false
        }
    }

    /**
     * PRD 20.2 APP_REJOIN: the SDK gave up, so check the session, get a new token and connect again, with backoff.
     * Stops at "class ended", "removed"/"not allowed", or after 5 tries / 2 minutes (FAILED, Retry offered).
     */
    private fun startRejoin(micWasOn: Boolean) {
        val sessionId = _state.value.sessionId ?: return
        val restoreMic = Recovery.restoreMicAfterRejoin(micWasOn, mutedByTeacher)
        lastMicOn = micWasOn
        rejoinJob?.cancel()
        val since = System.currentTimeMillis()
        _state.update { it.copy(status = ClassroomStatus.Rejoining, rejoinAttempt = 0, participants = emptyList(), weakNotice = null, pausedForCall = false) }
        rejoinJob = scope.launch {
            var attempt = 0
            while (true) {
                val wait = Recovery.nextRejoinDelay(attempt, since, System.currentTimeMillis())
                if (wait == null) {
                    _state.update { it.copy(status = ClassroomStatus.Failed) }
                    return@launch
                }
                _state.update { it.copy(rejoinAttempt = attempt) }
                delay(wait)
                try {
                    val session = api.require { session(sessionId) }
                    if (!session.isLive) {
                        finish(EndReason.ClassEnded)
                        return@launch
                    }
                    if (connect(api.require { join(sessionId) }, restoreMic)) return@launch
                } catch (e: ApiException) {
                    if (e.code in Recovery.finalJoinErrors) {
                        _state.update { it.copy(status = ClassroomStatus.Ended, endReason = EndReason.Failed, error = e, endedAtMillis = System.currentTimeMillis()) }
                        return@launch
                    }
                }
                attempt++
            }
        }
    }

    /** From the "Couldn't connect" screen (visible, so the foreground service may start again). */
    fun retry() {
        if (_state.value.status == ClassroomStatus.Failed) startRejoin(lastMicOn)
    }

    fun toggleMic() = withRoom { r ->
        val enable = !r.localParticipant.isMicrophoneEnabled
        selfMuting = !enable
        if (enable) mutedByTeacher = false
        r.localParticipant.setMicrophoneEnabled(enable)
        _state.update { it.copy(notice = null) }
        refresh(r)
    }

    /** Camera permission must already be granted (asked by the screen when the user taps Camera). */
    fun toggleCamera() = withRoom { r ->
        if (_state.value.audioOnly) return@withRoom
        r.localParticipant.setCameraEnabled(!r.localParticipant.isCameraEnabled)
        refresh(r)
    }

    /**
     * Front ↔ back camera, for teacher and student alike. Switches the running camera without unpublishing it (the
     * others keep seeing the video). Offered only while the camera is on: turning it off and on again keeps the same
     * track, so it keeps the chosen camera; a rejoin creates a new track from the room defaults set here.
     */
    fun switchCamera() = withRoom { r ->
        val state = _state.value
        if (!state.canSwitchCamera || !r.localParticipant.isCameraEnabled) return@withRoom
        val track = r.localParticipant.getTrackPublication(Track.Source.CAMERA)?.track as? LocalVideoTrack ?: return@withRoom
        val next = CameraSwitch.next(state.cameraPosition)
        track.switchCamera(position = next)
        val now = track.options.position ?: next // What the SDK actually opened.
        r.videoTrackCaptureDefaults = r.videoTrackCaptureDefaults.copy(position = now)
        _state.update { it.copy(cameraPosition = now) }
        refresh(r)
    }

    /** Audio-first (PRD 18.3, FR-LIVE-12): stop receiving video and turn the camera off. */
    fun toggleAudioOnly() = withRoom { r ->
        val audioOnly = !_state.value.audioOnly
        _state.update { it.copy(audioOnly = audioOnly, weakNotice = null) }
        applyAudioOnly(r)
        if (audioOnly) r.localParticipant.setCameraEnabled(false)
        refresh(r)
    }

    fun clearNotice() = _state.update { it.copy(notice = null) }

    fun clearHandNotice() = _state.update { it.copy(handNotice = null) }

    /** Students: raise or lower our hand. The server sets it on us (state follows from the attribute), so everyone sees it. */
    suspend fun setHand(raised: Boolean) {
        val id = _state.value.sessionId ?: return
        api.call { hand(id, HandRequest(raised)) }
    }

    /** Teacher: lower a student's hand. */
    suspend fun lowerHand(userId: String) {
        _state.value.sessionId?.let { id -> api.call { lowerHand(id, userId) } }
    }

    /** Teacher: show one student large for everyone, or stop. */
    suspend fun highlight(userId: String, on: Boolean) {
        _state.value.sessionId?.let { id -> api.call { spotlight(id, userId, SpotlightRequest(on)) } }
    }

    /** Students who are not in the class now. */
    suspend fun reminders(): Reminders? = _state.value.sessionId?.let { id -> api.call { reminders(id) } }

    /** Rings one missing student's phone, or everyone who may be rung now. Ring only: nobody can talk through it. */
    suspend fun ring(studentId: String?): RingResponse? = _state.value.sessionId?.let { id -> api.call { ring(id, RingRequest(studentId)) } }

    /** Sends a comment through the API (checked there: length, rate, still in the class). */
    suspend fun postComment(text: String) {
        val id = _state.value.sessionId ?: return
        val sent = api.require { postComment(id, PostCommentRequest(text.trim())) }
        _state.update { it.copy(comments = Interactions.merge(it.comments, listOf(sent))) }
    }

    /** The comments are on screen (no unread count) or not. */
    fun setCommentsVisible(visible: Boolean) {
        commentsVisible = visible
        if (visible) _state.update { it.copy(unreadComments = 0) }
    }

    /** After every connect: comments sent while we were away. */
    private fun loadComments() {
        val id = _state.value.sessionId ?: return
        scope.launch {
            val list = runCatching { api.call { comments(id) } }.getOrNull() ?: return@launch // Shown again on the next reconnect.
            receiveComments(list, countUnread = false)
        }
    }

    /** Notices sent while the connection was down are lost, so ask whether we became, or stopped being, the class helper. */
    private fun checkHelperRole() {
        if (_state.value.isTeacher) return
        scope.launch {
            val now = try {
                reminders()
                true
            } catch (e: ApiException) {
                if (e.code != "NOT_CLASS_HELPER") return@launch // Unknown: keep what we have.
                false
            }
            setHelper(now)
        }
    }

    private fun setHelper(on: Boolean) = _state.update {
        when {
            on == it.canRemind -> it
            on -> it.copy(canRemind = true, notice = ClassroomNotice.ChosenAsHelper)
            else -> it.copy(canRemind = false, notice = it.notice.takeIf { n -> n != ClassroomNotice.ChosenAsHelper })
        }
    }

    private fun receiveComments(incoming: List<ClassComment>, countUnread: Boolean) {
        val me = room?.localParticipant?.identity?.value
        _state.update {
            val merged = Interactions.merge(it.comments, incoming)
            val newFromOthers = merged.count { c -> c.userId != me && it.comments.none { old -> old.id == c.id } }
            it.copy(comments = merged, unreadComments = if (countUnread && !commentsVisible) it.unreadComments + newFromOthers else it.unreadComments)
        }
    }

    fun clearWeakNotice() = _state.update { it.copy(weakNotice = null) }

    /** Leaves; the class continues for others (FR-LIVE-11). */
    fun leave() {
        val id = _state.value.sessionId
        if (id != null && isActive) scope.launch { runCatching { api.call { leave(id) } } }
        rejoinJob?.cancel()
        release()
        _state.update {
            it.copy(status = ClassroomStatus.Ended, endReason = EndReason.Left, endedAtMillis = System.currentTimeMillis(), weakNotice = null, pausedForCall = false)
        }
    }

    /** Teacher only: ends the class for everyone (FR-SES-03). The server deletes the room, which disconnects us. */
    suspend fun endClass() {
        val id = _state.value.sessionId ?: return
        api.call { end(id) }
    }

    suspend fun mute(userId: String) {
        _state.value.sessionId?.let { id -> api.call { mute(id, userId) } }
    }

    suspend fun muteAll(): Int = _state.value.sessionId?.let { id -> api.call { muteAll(id) }?.mutedCount } ?: 0

    suspend fun remove(userId: String) {
        _state.value.sessionId?.let { id -> api.call { remove(id, userId) } }
    }

    /** Forget a finished class so the next one starts clean. */
    fun reset() {
        if (!isActive) {
            rejoinJob?.cancel()
            _state.value = ClassroomState()
        }
    }

    private fun onEvent(r: Room, event: RoomEvent) {
        when (event) {
            is RoomEvent.Reconnecting -> _state.update { it.copy(status = ClassroomStatus.Reconnecting) }
            is RoomEvent.Reconnected -> {
                _state.update { it.copy(status = ClassroomStatus.Connected) }
                loadComments()
                checkHelperRole()
            }
            is RoomEvent.TrackPublished -> applyAudioOnly(r)
            is RoomEvent.TrackMuted -> if (event.participant == r.localParticipant && event.publication.source == Track.Source.MICROPHONE) {
                if (!selfMuting) {
                    mutedByTeacher = true
                    if (_state.value.notice == null) _state.update { it.copy(notice = ClassroomNotice.MutedByTeacher) }
                }
            }
            is RoomEvent.ConnectionQualityChanged -> if (event.participant == r.localParticipant) {
                val poor = event.quality == ConnectionQuality.POOR || event.quality == ConnectionQuality.LOST
                if (poor && poorSince == null) poorSince = System.currentTimeMillis()
                if (!poor) {
                    poorSince = null
                    switchedThisPeriod = false
                }
            }
            is RoomEvent.DataReceived -> when (event.topic) {
                NOTICE_TOPIC -> if (!_state.value.isTeacher) {
                    val type = runCatching { json.parseToJsonElement(event.data.decodeToString()).jsonObject["type"]?.jsonPrimitive?.content }.getOrNull()
                    when (type) {
                        "muted" -> _state.update { it.copy(notice = ClassroomNotice.MutedByTeacher) }
                        "muted_all" -> _state.update { it.copy(notice = ClassroomNotice.MutedEveryone) }
                        "helper_on" -> setHelper(true)
                        "helper_off" -> setHelper(false)
                    }
                    if (type == "muted" || type == "muted_all") mutedByTeacher = true
                }
                Interactions.COMMENT_TOPIC -> Interactions.parseComment(event.data)?.let { receiveComments(listOf(it), countUnread = true) }
            }
            // A hand went up: tell the teacher (the list shows it too).
            is RoomEvent.ParticipantAttributesChanged ->
                if (_state.value.isTeacher && event.participant != r.localParticipant && Interactions.handRaisedAt(event.changedAttributes) != null) {
                    _state.update { it.copy(handNotice = event.participant.name?.takeIf { n -> n.isNotBlank() } ?: "—") }
                }
            is RoomEvent.Disconnected -> {
                val micWasOn = r.localParticipant.isMicrophoneEnabled
                val reason = Recovery.endReasonFor(event.reason)
                if (reason == null) {
                    release()
                    startRejoin(micWasOn)
                } else {
                    finish(reason)
                }
                return
            }
            else -> Unit
        }
        if (event is RoomEvent.TrackMuted || event is RoomEvent.TrackUnmuted) selfMuting = false
        refresh(r)
    }

    private fun finish(reason: EndReason) {
        release()
        _state.update {
            it.copy(status = ClassroomStatus.Ended, endReason = reason, endedAtMillis = System.currentTimeMillis(), weakNotice = null, pausedForCall = false)
        }
    }

    /** Once a second while connected: weak-connection fallback (PRD 18.3) and phone calls (PRD 20.4). */
    private fun startTicker(r: Room) {
        tickerJob?.cancel()
        tickerJob = scope.launch {
            while (isActive) {
                delay(1_000)
                if (room !== r) break
                runCatching { tick(r) }
            }
        }
    }

    private suspend fun tick(r: Room) {
        val local = r.localParticipant
        val actions = Recovery.weakConnectionActions(poorSince, System.currentTimeMillis(), local.isCameraEnabled, _state.value.audioOnly, switchedThisPeriod)
        if (actions.switchToAudioOnly) {
            switchedThisPeriod = true
            _state.update { it.copy(audioOnly = true, weakNotice = WeakNotice.AudioOnly) }
            applyAudioOnly(r)
        }
        if (actions.turnCameraOff) {
            local.setCameraEnabled(false)
            _state.update { it.copy(weakNotice = WeakNotice.CameraOff) }
        } else if (actions.suggestCameraOff && _state.value.weakNotice == null) {
            _state.update { it.copy(weakNotice = WeakNotice.SuggestCameraOff) }
        }

        // A phone call takes the mic: mute ourselves and say so; afterwards the mic stays off until the user unmutes.
        val inCall = Recovery.isPhoneCall(audioManager.mode)
        if (inCall && !_state.value.pausedForCall) {
            if (local.isMicrophoneEnabled) {
                selfMuting = true
                local.setMicrophoneEnabled(false)
            }
            _state.update { it.copy(pausedForCall = true) }
        } else if (!inCall && _state.value.pausedForCall) {
            _state.update { it.copy(pausedForCall = false, notice = ClassroomNotice.CallEnded) }
        }
        refresh(r)
    }

    private fun applyAudioOnly(r: Room) {
        val subscribe = !_state.value.audioOnly
        r.remoteParticipants.values
            .flatMap { it.trackPublications.values }
            .filterIsInstance<RemoteTrackPublication>()
            .filter { it.kind == Track.Kind.VIDEO }
            .forEach { it.setSubscribed(subscribe) }
    }

    private fun refresh(r: Room) {
        val audioOnly = _state.value.audioOnly
        val all = listOf<Participant>(r.localParticipant) + r.remoteParticipants.values
        val ui = all.map { p ->
            val isTeacher = p.attributes["role"] == "teacher"
            val camera = p.getTrackPublication(Track.Source.CAMERA)?.takeIf { !it.muted }?.track as? VideoTrack
            RoomParticipant(
                userId = p.identity?.value.orEmpty(),
                name = p.name?.takeIf { it.isNotBlank() } ?: "—",
                isLocal = p == r.localParticipant,
                isTeacher = isTeacher,
                micOn = p.isMicrophoneEnabled,
                cameraOn = p.isCameraEnabled,
                mirrored = CameraSwitch.mirror(p == r.localParticipant, _state.value.cameraPosition),
                speaking = p.isSpeaking,
                quality = p.connectionQuality,
                video = if (audioOnly && p != r.localParticipant) null else camera,
                handRaisedAt = Interactions.handRaisedAt(p.attributes),
                highlighted = Interactions.isHighlighted(p.attributes),
            )
        }.sortedWith(compareByDescending<RoomParticipant> { it.isTeacher }.thenBy { it.handRaisedAt ?: Long.MAX_VALUE }.thenBy { it.name })
        _state.update {
            it.copy(
                participants = ui,
                micOn = r.localParticipant.isMicrophoneEnabled,
                cameraOn = r.localParticipant.isCameraEnabled,
                handRaised = Interactions.handRaisedAt(r.localParticipant.attributes) != null,
            )
        }
    }

    private fun withRoom(action: suspend (Room) -> Unit) {
        val r = room ?: return
        scope.launch { runCatching { action(r) } }
    }

    private fun release() {
        tickerJob?.cancel()
        tickerJob = null
        eventsJob?.cancel()
        eventsJob = null
        room?.disconnect()
        room?.release()
        room = null
    }

    companion object {
        const val NOTICE_TOPIC = "alnoor.moderation"
    }
}
