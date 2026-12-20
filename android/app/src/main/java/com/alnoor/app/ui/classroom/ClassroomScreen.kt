package com.alnoor.app.ui.classroom

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.alnoor.app.R
import com.alnoor.app.data.api.MissingStudent
import com.alnoor.app.data.api.Reminders
import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.livekit.ClassroomManager
import com.alnoor.app.livekit.ClassroomNotice
import com.alnoor.app.livekit.ClassroomService
import com.alnoor.app.livekit.ClassroomState
import com.alnoor.app.livekit.ClassroomStatus
import com.alnoor.app.livekit.EndReason
import com.alnoor.app.livekit.Interactions
import com.alnoor.app.livekit.Recovery
import com.alnoor.app.livekit.WeakNotice
import com.alnoor.app.livekit.RoomParticipant
import com.alnoor.app.ui.common.Avatar
import com.alnoor.app.ui.common.ConfirmDialog
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.SecondaryButton
import com.alnoor.app.ui.common.TonalButton
import com.alnoor.app.ui.common.ErrorMessage
import com.alnoor.app.ui.common.Formats
import com.alnoor.app.ui.common.GoldButton
import com.alnoor.app.ui.theme.DeepEmerald
import com.alnoor.app.ui.theme.SubtleGold
import io.livekit.android.compose.ui.RendererType
import io.livekit.android.compose.ui.ScaleType
import io.livekit.android.compose.ui.VideoTrackView
import io.livekit.android.room.participant.ConnectionQuality
import io.livekit.android.room.track.CameraPosition
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Live classroom (PRD 11.2 screens 9–12). The [ClassroomManager] owns the call; this screen only shows it. */
@Composable
fun ClassroomScreen(manager: ClassroomManager, sessionId: String, classTitle: String, onExit: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val state by manager.state.collectAsStateWithLifecycle()
    var micDenied by remember { mutableStateOf(false) }
    var requested by rememberSaveable { mutableStateOf(false) }

    fun joinNow() {
        scope.launch {
            manager.join(sessionId, classTitle)
            if (manager.isActive) ClassroomService.start(context) // From the visible screen (PRD 20.4).
        }
    }

    val notifications = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { joinNow() }
    val mic = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (!granted) {
            micDenied = true
        } else if (Build.VERSION.SDK_INT >= 33 && !granted(context, Manifest.permission.POST_NOTIFICATIONS)) {
            notifications.launch(Manifest.permission.POST_NOTIFICATIONS) // The in-class notification; the class works without it.
        } else {
            joinNow()
        }
    }

    LaunchedEffect(sessionId) {
        if (requested) return@LaunchedEffect
        requested = true
        if (manager.isActive && state.sessionId == sessionId) return@LaunchedEffect
        manager.reset()
        if (granted(context, Manifest.permission.RECORD_AUDIO)) {
            if (Build.VERSION.SDK_INT >= 33 && !granted(context, Manifest.permission.POST_NOTIFICATIONS)) {
                notifications.launch(Manifest.permission.POST_NOTIFICATIONS)
            } else {
                joinNow()
            }
        } else {
            mic.launch(Manifest.permission.RECORD_AUDIO)
        }
    }

    // The screen stays on for the whole class, for teacher and student (owner request 2026-12-08).
    val view = LocalView.current
    val keepOn = ClassroomUiRules.keepScreenOn(state.status)
    DisposableEffect(view, keepOn) {
        view.keepScreenOn = keepOn
        onDispose { view.keepScreenOn = false }
    }

    when {
        // T17: without the mic the student can still listen; the Mic button asks again later.
        micDenied -> Centered {
            Text(stringResource(R.string.classroom_mic_explain))
            Text(stringResource(R.string.classroom_mic_permission), color = MaterialTheme.colorScheme.error)
            PrimaryButton(stringResource(R.string.classroom_listen_only), onClick = { micDenied = false; joinNow() }, icon = R.drawable.ic_volume_up, large = true)
            SecondaryButton(stringResource(R.string.open_settings), onClick = { openAppSettings(context) }, icon = R.drawable.ic_mic)
            SecondaryButton(stringResource(R.string.classroom_back), onClick = onExit, icon = R.drawable.ic_arrow_back)
        }
        state.status == ClassroomStatus.Ended -> EndedScreen(state, onRejoin = {
            manager.reset()
            requested = false
            joinNow()
        }, onExit = { manager.reset(); onExit() })
        state.status == ClassroomStatus.Rejoining -> Centered {
            CircularProgressIndicator()
            Text(stringResource(R.string.classroom_rejoining_title), style = MaterialTheme.typography.headlineSmall)
            Text(stringResource(R.string.classroom_rejoining_body, state.rejoinAttempt + 1, Recovery.MAX_ATTEMPTS), modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
            SecondaryButton(stringResource(R.string.classroom_leave), onClick = { manager.leave(); manager.reset(); onExit() }, icon = R.drawable.ic_logout)
        }
        state.status == ClassroomStatus.Failed -> Centered {
            Text(stringResource(R.string.classroom_failed_title), style = MaterialTheme.typography.headlineSmall)
            Text(stringResource(R.string.classroom_failed_body))
            PrimaryButton(stringResource(R.string.classroom_retry), onClick = { manager.retry(); ClassroomService.start(context) }, icon = R.drawable.ic_refresh, large = true)
            SecondaryButton(stringResource(R.string.classroom_back), onClick = { manager.leave(); manager.reset(); onExit() }, icon = R.drawable.ic_arrow_back)
        }
        state.status == ClassroomStatus.Idle || state.status == ClassroomStatus.Joining -> Centered {
            CircularProgressIndicator()
            Text(stringResource(R.string.classroom_joining))
        }
        else -> LiveRoom(state, manager)
    }
}

private fun granted(context: android.content.Context, permission: String) =
    ContextCompat.checkSelfPermission(context, permission) == PackageManager.PERMISSION_GRANTED

/** The app's page in system settings, where a refused permission can be allowed (PRD 21.1 "Device permissions"). */
private fun openAppSettings(context: android.content.Context) {
    context.startActivity(
        android.content.Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.fromParts("package", context.packageName, null))
            .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK),
    )
}

@Composable
private fun Centered(content: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) { content() }
}

@Composable
private fun EndedScreen(state: ClassroomState, onRejoin: () -> Unit, onExit: () -> Unit) = Centered {
    Text(stringResource(R.string.classroom_ended_title), style = MaterialTheme.typography.headlineSmall)
    when (state.endReason) {
        EndReason.ClassEnded -> Text(stringResource(R.string.classroom_ended_body))
        EndReason.Removed -> Text(stringResource(R.string.classroom_removed_body))
        EndReason.Left -> Text(stringResource(R.string.classroom_left_body))
        EndReason.Duplicate -> Text(stringResource(R.string.classroom_duplicate_body))
        EndReason.Failed, null -> state.error?.let { ErrorMessage(it) }
    }
    val joined = state.joinedAtMillis
    val ended = state.endedAtMillis
    if (joined != null && ended != null && state.endReason != EndReason.Failed) {
        Text(stringResource(R.string.classroom_duration, ((ended - joined) / 60_000).toInt()))
    }
    // Rejoin is offered while the class may still be live (left or connection lost), never after removal or end.
    if (state.endReason == EndReason.Left ||
        (state.endReason == EndReason.Failed && state.error?.code == ApiException.NETWORK_ERROR)
    ) {
        PrimaryButton(stringResource(R.string.classroom_rejoin), onClick = onRejoin, icon = R.drawable.ic_play, large = true)
    }
    SecondaryButton(stringResource(R.string.classroom_back), onClick = onExit, icon = R.drawable.ic_arrow_back)

    // The class was ended (by the teacher, or automatically): say so in a pop-up; End closes the class screen.
    if (state.endReason == EndReason.ClassEnded) {
        AlertDialog(
            onDismissRequest = onExit,
            title = { Text(stringResource(R.string.classroom_ended_title)) },
            text = { Text(stringResource(R.string.classroom_ended_body)) },
            confirmButton = {
                PrimaryButton(stringResource(R.string.classroom_ended_close), onClick = onExit, icon = R.drawable.ic_check_circle)
            },
        )
    }
}

/** Status line under the header (PRD 20.1 / 18.3): yellow-tinted, read out by screen readers. */
@Composable
private fun Banner(text: String, onDismiss: (() -> Unit)? = null) {
    Surface(color = MaterialTheme.colorScheme.tertiaryContainer, shape = RoundedCornerShape(8.dp), modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(text, modifier = Modifier.weight(1f).semantics { liveRegion = LiveRegionMode.Polite })
            if (onDismiss != null) TextButton(onClick = onDismiss) { Text(stringResource(R.string.done)) }
        }
    }
}

private sealed interface Confirm {
    data object MuteAll : Confirm
    data class Remove(val p: RoomParticipant) : Confirm
}

/** Which bottom sheet is open: participants, comments, missing students, or the "More" options. */
private enum class Sheet { People, Comments, Missing, More }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun LiveRoom(state: ClassroomState, manager: ClassroomManager) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var sheet by remember { mutableStateOf<Sheet?>(null) }
    var confirm by remember { mutableStateOf<Confirm?>(null) }
    var confirmEnd by remember { mutableStateOf(false) }
    var handBusy by remember { mutableStateOf(false) }
    // The unread count stops while the comments are on screen.
    DisposableEffect(sheet) {
        manager.setCommentsVisible(sheet == Sheet.Comments)
        onDispose { manager.setCommentsVisible(false) }
    }
    var actionError by remember { mutableStateOf<ApiException?>(null) }
    var permissionNotice by remember { mutableStateOf<Int?>(null) }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) manager.toggleCamera() else permissionNotice = R.string.classroom_camera_permission // T18
    }
    val micPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) {
            permissionNotice = null
            manager.toggleMic()
        } else {
            permissionNotice = R.string.classroom_mic_permission
        }
    }

    fun run(block: suspend () -> Unit) {
        actionError = null
        scope.launch {
            try {
                block()
            } catch (e: ApiException) {
                actionError = e
            }
        }
    }

    val teacher = state.participants.firstOrNull { it.isTeacher }
    // The highlighted student takes the large tile for everyone; the teacher then moves to the grid (2026-12-14).
    val highlighted = state.participants.firstOrNull { it.highlighted }
    val main = highlighted ?: teacher
    val others = state.participants.filter { it.userId != main?.userId }
    val toggleMic = { if (state.micOn || granted(context, Manifest.permission.RECORD_AUDIO)) manager.toggleMic() else micPermission.launch(Manifest.permission.RECORD_AUDIO) }

    // Full screen for any video (owner request 2026-12-08). Back, or the participant leaving or turning the camera off, returns.
    var fullscreenId by rememberSaveable { mutableStateOf<String?>(null) }
    val fullscreen = ClassroomUiRules.fullscreenTarget(state.participants, fullscreenId)
    LaunchedEffect(fullscreenId, fullscreen) { if (fullscreenId != null && fullscreen == null) fullscreenId = null }
    if (fullscreen != null) {
        FullscreenVideo(fullscreen, manager, micOn = state.micOn, onMic = toggleMic, onExit = { fullscreenId = null })
        return
    }

    // The controls float over the bottom of the screen (owner request 2026-12-10): before, the teacher's tall control area
    // squeezed the video so the full-screen button could only be reached by scrolling. Everything above stays clear of it.
    Box(Modifier.fillMaxSize()) {
    Column(Modifier.fillMaxSize().padding(start = 12.dp, end = 12.dp, top = 12.dp, bottom = ControlBarSpace), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            val reconnecting = state.status == ClassroomStatus.Reconnecting
            Surface(shape = RoundedCornerShape(50), color = if (reconnecting) MaterialTheme.colorScheme.tertiaryContainer else MaterialTheme.colorScheme.primary) {
                Text(
                    stringResource(if (reconnecting) R.string.classroom_reconnecting else R.string.classroom_connected),
                    color = if (reconnecting) MaterialTheme.colorScheme.onTertiaryContainer else Color.White, // Both above 4.5:1.
                    style = MaterialTheme.typography.labelMedium,
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp).semantics { liveRegion = LiveRegionMode.Polite },
                )
            }
            Text(state.classTitle, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            if (state.isTeacher) {
                // The confirmation opens right under this button (owner request 2026-12-11), not somewhere else on screen.
                Box {
                    Button(
                        onClick = { confirmEnd = true },
                        modifier = Modifier.heightIn(min = 48.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error, contentColor = MaterialTheme.colorScheme.onError),
                        contentPadding = PaddingValues(horizontal = 14.dp),
                    ) {
                        Icon(painterResource(R.drawable.ic_stop), contentDescription = null, modifier = Modifier.size(18.dp))
                        Text(stringResource(R.string.classroom_end), modifier = Modifier.padding(start = 6.dp))
                    }
                    DropdownMenu(
                        expanded = confirmEnd,
                        onDismissRequest = { confirmEnd = false },
                        shape = RoundedCornerShape(20.dp),
                        containerColor = Color.White,
                    ) {
                        Column(Modifier.width(280.dp).padding(horizontal = 16.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                            Text(stringResource(R.string.classroom_end_confirm), style = MaterialTheme.typography.titleMedium)
                            Text(stringResource(R.string.classroom_end_confirm_body), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                SecondaryButton(stringResource(R.string.cancel), onClick = { confirmEnd = false }, modifier = Modifier.weight(1f))
                                PrimaryButton(
                                    stringResource(R.string.classroom_end),
                                    onClick = { confirmEnd = false; run { manager.endClass() } },
                                    danger = true,
                                    modifier = Modifier.weight(1f),
                                )
                            }
                        }
                    }
                }
            }
        }

        if (state.status == ClassroomStatus.Reconnecting) Banner(stringResource(R.string.classroom_reconnecting_banner))
        if (state.pausedForCall) Banner(stringResource(R.string.classroom_paused_call))
        state.weakNotice?.let { weak ->
            Banner(
                stringResource(
                    when (weak) {
                        WeakNotice.AudioOnly -> R.string.classroom_weak_audio_only
                        WeakNotice.SuggestCameraOff -> R.string.classroom_weak_suggest_camera
                        WeakNotice.CameraOff -> R.string.classroom_weak_camera_off
                    },
                ),
                onDismiss = manager::clearWeakNotice,
            )
        }
        state.notice?.let { notice ->
            Surface(color = MaterialTheme.colorScheme.secondaryContainer, shape = RoundedCornerShape(8.dp), modifier = Modifier.fillMaxWidth()) {
                Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        stringResource(
                            when (notice) {
                                ClassroomNotice.MutedEveryone -> R.string.classroom_muted_everyone
                                ClassroomNotice.MutedByTeacher -> R.string.classroom_muted_by_teacher
                                ClassroomNotice.CallEnded -> R.string.classroom_call_ended
                                ClassroomNotice.ChosenAsHelper -> R.string.classroom_chosen_helper
                            },
                        ),
                        modifier = Modifier.weight(1f).semantics { liveRegion = LiveRegionMode.Assertive },
                    )
                    TextButton(onClick = manager::clearNotice) { Text(stringResource(R.string.done)) }
                }
            }
        }
        state.handNotice?.let { name ->
            Surface(color = MaterialTheme.colorScheme.secondaryContainer, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
                Row(Modifier.padding(start = 12.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        stringResource(R.string.classroom_hand_notice, name),
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier.weight(1f).semantics { liveRegion = LiveRegionMode.Polite },
                    )
                    TextButton(onClick = { manager.clearHandNotice(); sheet = Sheet.People }, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.classroom_see)) }
                    TextButton(onClick = manager::clearHandNotice, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.done)) }
                }
            }
        }
        actionError?.let { ErrorMessage(it) }
        permissionNotice?.let { text ->
            Surface(color = MaterialTheme.colorScheme.errorContainer, shape = RoundedCornerShape(8.dp), modifier = Modifier.fillMaxWidth()) {
                Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(text), modifier = Modifier.weight(1f).semantics { liveRegion = LiveRegionMode.Polite })
                    TextButton(onClick = { openAppSettings(context) }) { Text(stringResource(R.string.open_settings)) }
                }
            }
        }

        // Teacher tile on top (PRD 11.2 layout), always a fixed share of the screen so its full-screen button is in view.
        // Video when the camera is on, otherwise initials.
        Box(Modifier.fillMaxWidth().weight(if (others.isEmpty()) 1f else 0.55f)) {
            if (main != null) Tile(main, manager, large = true, onFullscreen = { fullscreenId = main.userId }) else Text(stringResource(R.string.classroom_teacher_not_here), modifier = Modifier.align(Alignment.Center))
        }

        if (others.isNotEmpty()) {
            LazyVerticalGrid(columns = GridCells.Fixed(3), modifier = Modifier.weight(0.45f), verticalArrangement = Arrangement.spacedBy(6.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                items(others, key = { it.userId }) { Tile(it, manager, large = false, onFullscreen = { fullscreenId = it.userId }) }
            }
        }
    }

        // Floating dark green control bar: one row of round buttons, the same for teacher and student.
        Surface(
            shape = RoundedCornerShape(32.dp),
            color = DeepEmerald,
            contentColor = Color.White,
            shadowElevation = 8.dp,
            modifier = Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(horizontal = 10.dp, vertical = 10.dp),
        ) {
            Row(Modifier.padding(horizontal = 4.dp, vertical = 8.dp)) {
                val micText = stringResource(if (state.micOn) R.string.classroom_mic_on else R.string.classroom_mic_off)
                BarButton(R.drawable.ic_mic, stringResource(R.string.classroom_bar_mic), micText, if (state.micOn) BarStyle.On else BarStyle.Warn, toggleMic, Modifier.weight(1f))
                val camText = stringResource(if (state.cameraOn) R.string.classroom_camera_on else R.string.classroom_camera_off)
                BarButton(
                    R.drawable.ic_videocam, stringResource(R.string.classroom_bar_camera), camText, if (state.cameraOn) BarStyle.On else BarStyle.Off,
                    onClick = { if (state.cameraOn || granted(context, Manifest.permission.CAMERA)) manager.toggleCamera() else camera.launch(Manifest.permission.CAMERA) },
                    modifier = Modifier.weight(1f),
                    enabled = !state.audioOnly,
                )
                // Students raise a hand (owner request 2026-12-11); gold while it is up.
                if (!state.isTeacher) {
                    BarButton(
                        R.drawable.ic_hand,
                        stringResource(if (state.handRaised) R.string.classroom_bar_hand_down else R.string.classroom_bar_hand),
                        stringResource(if (state.handRaised) R.string.classroom_lower_hand else R.string.classroom_raise_hand),
                        if (state.handRaised) BarStyle.On else BarStyle.Off,
                        onClick = {
                            handBusy = true
                            run { try { manager.setHand(!state.handRaised) } finally { handBusy = false } }
                        },
                        modifier = Modifier.weight(1f),
                        enabled = !handBusy,
                    )
                }
                BarButton(
                    R.drawable.ic_chat, stringResource(R.string.classroom_bar_chat),
                    if (state.unreadComments > 0) stringResource(R.string.classroom_comments_unread, state.unreadComments) else stringResource(R.string.classroom_comments),
                    BarStyle.Off, { sheet = Sheet.Comments }, Modifier.weight(1f), badge = state.unreadComments,
                )
                if (state.isTeacher) {
                    BarButton(
                        R.drawable.ic_group, stringResource(R.string.classroom_bar_people, state.participants.size),
                        stringResource(R.string.classroom_participants, state.participants.size), BarStyle.Off, { sheet = Sheet.People }, Modifier.weight(1f),
                        badge = state.participants.count { it.handRaisedAt != null },
                    )
                }
                // Flip camera, Audio only (and People for students) live under More, so the bar keeps big buttons.
                BarButton(R.drawable.ic_more, stringResource(R.string.classroom_bar_more), stringResource(R.string.classroom_more_options), BarStyle.Off, { sheet = Sheet.More }, Modifier.weight(1f))
                BarButton(R.drawable.ic_logout, stringResource(R.string.classroom_leave), stringResource(R.string.classroom_leave), BarStyle.Warn, manager::leave, Modifier.weight(1f))
            }
        }
    }

    if (sheet == Sheet.Comments) {
        ModalBottomSheet(onDismissRequest = { sheet = null }) {
            CommentsSheet(state, onSend = manager::postComment)
        }
    }

    // Closes by itself if the teacher ends the helper's role.
    if (sheet == Sheet.Missing && state.canRemind) {
        ModalBottomSheet(onDismissRequest = { sheet = null }) { MissingSheet(manager) }
    }

    if (sheet == Sheet.More) {
        ModalBottomSheet(onDismissRequest = { sheet = null }) {
            Column(Modifier.padding(start = 16.dp, end = 16.dp, bottom = 24.dp)) {
                Text(stringResource(R.string.classroom_more_options), style = MaterialTheme.typography.titleMedium, modifier = Modifier.padding(bottom = 8.dp))
                if (state.canRemind) {
                    OptionRow(R.drawable.ic_bell, stringResource(R.string.ring_missing), onClick = { sheet = Sheet.Missing })
                }
                // Front/back camera (teacher and student), only while the camera is on and the phone has both.
                if (state.cameraOn && state.canSwitchCamera) {
                    OptionRow(
                        R.drawable.ic_flip_camera,
                        stringResource(if (state.cameraPosition == CameraPosition.FRONT) R.string.classroom_use_back_camera else R.string.classroom_use_front_camera),
                        onClick = { manager.switchCamera(); sheet = null },
                    )
                }
                OptionRow(R.drawable.ic_volume_up, stringResource(R.string.classroom_audio_only), onClick = manager::toggleAudioOnly) {
                    Switch(checked = state.audioOnly, onCheckedChange = { manager.toggleAudioOnly() })
                }
                if (!state.isTeacher) {
                    OptionRow(R.drawable.ic_group, stringResource(R.string.classroom_participants, state.participants.size), onClick = { sheet = Sheet.People })
                }
            }
        }
    }

    if (sheet == Sheet.People) {
        ModalBottomSheet(onDismissRequest = { sheet = null }) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.classroom_participants, state.participants.size), style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                    if (state.isTeacher) {
                        TonalButton(stringResource(R.string.classroom_mute_all), onClick = { confirm = Confirm.MuteAll }, icon = R.drawable.ic_mic)
                    }
                }
                LazyColumn(Modifier.fillMaxWidth().heightIn(max = 480.dp)) {
                    items(state.participants, key = { it.userId }) { p ->
                        Row(Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(vertical = 6.dp), verticalAlignment = Alignment.Top, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Avatar(p.name)
                            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                Text(
                                    (if (p.handRaisedAt != null) "✋ " else "") + p.name + (if (p.isLocal) " " + stringResource(R.string.classroom_you) else "") +
                                        if (p.isTeacher) " · " + stringResource(R.string.classroom_teacher) else "",
                                    fontWeight = FontWeight.SemiBold,
                                )
                                Text(
                                    listOf(
                                        stringResource(if (p.micOn) R.string.classroom_mic_on else R.string.classroom_mic_off),
                                        stringResource(if (p.cameraOn) R.string.classroom_camera_on else R.string.classroom_camera_off),
                                        quality(p.quality),
                                    ).joinToString(" · "),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                if (state.isTeacher && !p.isLocal) {
                                    SecondaryButton(
                                        stringResource(if (p.highlighted) R.string.classroom_highlight_stop else R.string.classroom_highlight),
                                        onClick = { run { manager.highlight(p.userId, !p.highlighted) } },
                                        icon = R.drawable.ic_fullscreen,
                                        modifier = Modifier.fillMaxWidth(),
                                    )
                                    // Under the name in one row of equal buttons, so they fit a narrow phone.
                                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                        if (p.handRaisedAt != null) {
                                            TonalButton(stringResource(R.string.classroom_lower_hand), onClick = { run { manager.lowerHand(p.userId) } }, modifier = Modifier.weight(1f))
                                        }
                                        SecondaryButton(stringResource(R.string.classroom_mute), onClick = { run { manager.mute(p.userId) } }, enabled = p.micOn, modifier = Modifier.weight(1f))
                                        SecondaryButton(stringResource(R.string.remove), onClick = { confirm = Confirm.Remove(p) }, danger = true, modifier = Modifier.weight(1f))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    when (val c = confirm) {
        Confirm.MuteAll -> ConfirmDialog(stringResource(R.string.classroom_mute_all_confirm), null, stringResource(R.string.classroom_mute_all),
            onConfirm = { confirm = null; run { manager.muteAll() } }, onDismiss = { confirm = null })
        is Confirm.Remove -> ConfirmDialog(stringResource(R.string.classroom_remove_confirm, c.p.name), null, stringResource(R.string.remove), danger = true,
            onConfirm = { confirm = null; run { manager.remove(c.p.userId) } }, onDismiss = { confirm = null })
        null -> Unit
    }
}

@Composable
private fun quality(q: ConnectionQuality): String = when (q) {
    ConnectionQuality.EXCELLENT, ConnectionQuality.GOOD -> "●●●"
    ConnectionQuality.POOR -> "●○○"
    ConnectionQuality.LOST -> "○○○"
    ConnectionQuality.UNKNOWN -> "…"
}

@Composable
private fun Tile(p: RoomParticipant, manager: ClassroomManager, large: Boolean, onFullscreen: (() -> Unit)? = null) {
    val ring = if (p.speaking || p.highlighted) MaterialTheme.colorScheme.secondary else Color.Transparent
    val description = "${p.name}, ${stringResource(if (p.micOn) R.string.classroom_mic_on else R.string.classroom_mic_off)}"
    Box(
        Modifier
            .then(if (large) Modifier.fillMaxSize() else Modifier.aspectRatio(1f))
            .clip(RoundedCornerShape(12.dp))
            .background(MaterialTheme.colorScheme.primaryContainer)
            .border(3.dp, ring, RoundedCornerShape(12.dp))
            .semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        val video = p.video
        if (video != null) {
            // TextureView: drawn inside the layout like any other view, so the video is clipped to its tile and can never
            // cover the control bar or other buttons (a SurfaceView sits in its own window layer).
            VideoTrackView(videoTrack = video, passedRoom = manager.currentRoom, mirror = p.mirrored, rendererType = RendererType.Texture, modifier = Modifier.fillMaxSize())
        } else {
            Box(
                Modifier.fillMaxHeight(if (large) 0.5f else 0.6f).aspectRatio(1f).clip(CircleShape).background(MaterialTheme.colorScheme.primary),
                contentAlignment = Alignment.Center,
            ) {
                Text(p.name.take(1).uppercase(), color = Color.White, style = if (large) MaterialTheme.typography.displaySmall else MaterialTheme.typography.titleLarge)
            }
        }
        Surface(
            color = Color.Black.copy(alpha = 0.55f),
            shape = RoundedCornerShape(topEnd = 8.dp),
            modifier = Modifier.align(Alignment.BottomStart),
        ) {
            Text(
                (if (p.handRaisedAt != null) "✋ " else "") + p.name + if (p.micOn) "" else " 🔇",
                color = Color.White,
                style = MaterialTheme.typography.labelMedium,
                modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
            )
        }
        if (video != null && onFullscreen != null) {
            // 48 dp touch target; the dark circle keeps the icon visible on any picture.
            IconButton(onClick = onFullscreen, modifier = Modifier.align(Alignment.TopEnd)) {
                Surface(color = Color.Black.copy(alpha = 0.55f), shape = CircleShape) {
                    Icon(
                        painterResource(R.drawable.ic_fullscreen),
                        contentDescription = stringResource(R.string.classroom_fullscreen, p.name),
                        tint = Color.White,
                        modifier = Modifier.padding(4.dp).size(24.dp),
                    )
                }
            }
        }
    }
}

/** One video over the whole screen (system bars hidden), with the microphone and a large way back. */
@Composable
private fun FullscreenVideo(p: RoomParticipant, manager: ClassroomManager, micOn: Boolean, onMic: () -> Unit, onExit: () -> Unit) {
    BackHandler(onBack = onExit)
    HideSystemBars()
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        p.video?.let { video ->
            // FitInside: the whole picture is visible, also when the phone is turned sideways.
            VideoTrackView(videoTrack = video, passedRoom = manager.currentRoom, mirror = p.mirrored, scaleType = ScaleType.FitInside, modifier = Modifier.fillMaxSize())
        }
        Surface(
            color = Color.Black.copy(alpha = 0.55f),
            shape = RoundedCornerShape(8.dp),
            modifier = Modifier.align(Alignment.TopStart).safeDrawingPadding().padding(12.dp),
        ) {
            Text((if (p.handRaisedAt != null) "✋ " else "") + p.name + if (p.micOn) "" else " 🔇", color = Color.White, modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp))
        }
        Row(
            Modifier.align(Alignment.BottomCenter).safeDrawingPadding().padding(16.dp),
            horizontalArrangement = Arrangement.spacedBy(12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Button(
                onClick = onMic,
                modifier = Modifier.heightIn(min = 56.dp),
                colors = if (micOn) {
                    ButtonDefaults.buttonColors(containerColor = Color.White, contentColor = DeepEmerald)
                } else {
                    ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error, contentColor = MaterialTheme.colorScheme.onError)
                },
            ) {
                Icon(painterResource(R.drawable.ic_mic), contentDescription = null, modifier = Modifier.size(22.dp))
                Text(stringResource(if (micOn) R.string.classroom_mic_on else R.string.classroom_mic_off), modifier = Modifier.padding(start = 8.dp))
            }
            GoldButton(stringResource(R.string.classroom_exit_fullscreen), onClick = onExit, icon = R.drawable.ic_fullscreen_exit)
        }
    }
}

/** Hides the status and navigation bars while shown (a swipe brings them back for a moment). */
@Composable
private fun HideSystemBars() {
    val view = LocalView.current
    DisposableEffect(view) {
        val window = view.context.findActivity()?.window
        val controller = window?.let { WindowCompat.getInsetsController(it, view) }
        controller?.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        controller?.hide(WindowInsetsCompat.Type.systemBars())
        onDispose { controller?.show(WindowInsetsCompat.Type.systemBars()) }
    }
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}

/** Height kept free at the bottom of the class screen for the floating control bar. */
private val ControlBarSpace = 116.dp

private enum class BarStyle { On, Off, Warn }

/**
 * One button of the floating control bar: a round icon with a short label below. Gold when on, see-through when off,
 * red for "microphone off" and Leave. [description] is the full state read by TalkBack ("Mic off"). A [badge] above 0
 * shows a small count (new comments, raised hands).
 */
@Composable
private fun BarButton(
    @androidx.annotation.DrawableRes icon: Int,
    label: String,
    description: String,
    style: BarStyle,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    badge: Int = 0,
) {
    val (circle, tint) = when {
        !enabled -> Color.White.copy(alpha = 0.08f) to Color.White.copy(alpha = 0.4f)
        style == BarStyle.On -> SubtleGold to DeepEmerald
        style == BarStyle.Warn -> MaterialTheme.colorScheme.error to Color.White
        else -> Color.White.copy(alpha = 0.16f) to Color.White
    }
    Column(
        modifier
            .clip(RoundedCornerShape(20.dp))
            .clickable(enabled = enabled, role = Role.Button, onClickLabel = null, onClick = onClick)
            .semantics(mergeDescendants = true) { contentDescription = description }
            .heightIn(min = 72.dp)
            .padding(vertical = 4.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically),
    ) {
        Box {
            Box(Modifier.size(44.dp).clip(CircleShape).background(circle), contentAlignment = Alignment.Center) {
                Icon(painterResource(icon), contentDescription = null, tint = tint, modifier = Modifier.size(24.dp))
            }
            if (badge > 0) {
                Box(
                    Modifier.align(Alignment.TopEnd).offset(x = 6.dp, y = (-4).dp).heightIn(min = 20.dp).clip(CircleShape).background(SubtleGold).padding(horizontal = 6.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(if (badge > 9) "9+" else badge.toString(), color = DeepEmerald, style = MaterialTheme.typography.labelSmall, fontWeight = FontWeight.Bold)
                }
            }
        }
        Text(
            label,
            style = MaterialTheme.typography.labelSmall,
            color = if (enabled) Color.White else Color.White.copy(alpha = 0.5f),
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.clearAndSetSemantics {},
        )
    }
}

/** A row in the "More" sheet: icon, label and an optional control at the end; the whole row is one 56 dp button. */
@Composable
private fun OptionRow(@androidx.annotation.DrawableRes icon: Int, label: String, onClick: () -> Unit, trailing: @Composable () -> Unit = {}) {
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable(role = Role.Button, onClick = onClick).heightIn(min = 56.dp).padding(horizontal = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        Box(Modifier.size(40.dp).clip(CircleShape).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
            Icon(painterResource(icon), contentDescription = null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(22.dp))
        }
        Text(label, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
        trailing()
    }
}

/**
 * Students who are not in the class, for the teacher and the class helper (PRD FR-NTF-03). Ring makes their phone ring
 * with Join and Cancel; nobody can talk or write through it. The server decides who may be rung and how often.
 */
@Composable
private fun MissingSheet(manager: ClassroomManager) {
    val scope = rememberCoroutineScope()
    var reminders by remember { mutableStateOf<Reminders?>(null) }
    var error by remember { mutableStateOf<ApiException?>(null) }
    var busy by remember { mutableStateOf(false) }
    var rung by remember { mutableStateOf<Int?>(null) }

    LaunchedEffect(Unit) {
        while (true) {
            if (!busy) {
                try {
                    manager.reminders()?.let { if (!busy) reminders = it }
                    error = null
                } catch (e: ApiException) {
                    error = e
                }
            }
            delay(10_000)
        }
    }

    fun ring(studentId: String?) {
        if (busy) return
        busy = true
        error = null
        rung = null
        scope.launch {
            try {
                manager.ring(studentId)?.let { reminders = it.reminders; rung = it.rung }
            } catch (e: ApiException) {
                error = e
            } finally {
                busy = false
            }
        }
    }

    Column(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        val missing = reminders?.missing
        Text(stringResource(R.string.ring_missing), style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.ring_explain), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        error?.let { ErrorMessage(it) }
        rung?.let { n -> Text(pluralStringResource(R.plurals.ring_done, n, n), color = MaterialTheme.colorScheme.primary, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite }) }
        when {
            missing == null -> if (error == null) CircularProgressIndicator(Modifier.align(Alignment.CenterHorizontally))
            missing.isEmpty() -> Text(stringResource(R.string.ring_everyone_here), modifier = Modifier.padding(vertical = 16.dp))
            else -> {
                LazyColumn(Modifier.fillMaxWidth().heightIn(max = 420.dp)) {
                    items(missing, key = { it.id }) { s ->
                        Row(Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Avatar(s.name)
                            Column(Modifier.weight(1f)) {
                                Text(s.name, fontWeight = FontWeight.SemiBold)
                                ringNote(s)?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                            }
                            TonalButton(stringResource(R.string.ring), onClick = { ring(s.id) }, icon = R.drawable.ic_bell, enabled = s.canRing && !busy)
                        }
                    }
                }
                if (missing.size > 1) {
                    PrimaryButton(stringResource(R.string.ring_all), onClick = { ring(null) }, enabled = !busy && missing.any { it.canRing }, icon = R.drawable.ic_bell, modifier = Modifier.fillMaxWidth())
                }
            }
        }
        // Only the teacher gets the history from the server.
        reminders?.history?.takeIf { it.isNotEmpty() }?.let { history ->
            Text(stringResource(R.string.ring_history), style = MaterialTheme.typography.titleSmall)
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 140.dp)) {
                items(history) { h ->
                    Text(stringResource(R.string.ring_history_row, Formats.time(h.rungAt), h.rungBy, h.studentName), style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}

@Composable
private fun ringNote(s: MissingStudent): String? = when (s.state) {
    "NoPhone" -> stringResource(R.string.ring_no_phone)
    "LimitReached" -> stringResource(R.string.ring_limit)
    "Wait" -> stringResource(R.string.ring_wait, ClassroomUiRules.waitMinutes(s.waitSeconds))
    else -> if (s.timesRung > 0) stringResource(R.string.ring_times, s.timesRung) else null
}

/**
 * Comments of the live class (owner request 2026-12-11), for teacher and students. Sent through the API (it checks the
 * length and how often), new ones arrive from the room. Not kept after the class.
 */
@Composable
private fun CommentsSheet(state: ClassroomState, onSend: suspend (String) -> Unit) {
    val scope = rememberCoroutineScope()
    var text by rememberSaveable { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<ApiException?>(null) }
    val listState = rememberLazyListState()
    val me = state.participants.firstOrNull { it.isLocal }?.userId
    LaunchedEffect(state.comments.size) { if (state.comments.isNotEmpty()) listState.animateScrollToItem(state.comments.lastIndex) }

    Column(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 16.dp).imePadding(), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text(stringResource(R.string.classroom_comments), style = MaterialTheme.typography.titleMedium)
        if (state.comments.isEmpty()) {
            Text(stringResource(R.string.classroom_comments_empty), color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(vertical = 16.dp))
        } else {
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 380.dp), state = listState, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(state.comments, key = { it.id }) { c ->
                    val mine = c.userId == me
                    Surface(
                        color = if (mine) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant,
                        shape = RoundedCornerShape(16.dp),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(Modifier.padding(horizontal = 12.dp, vertical = 8.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Text(if (mine) stringResource(R.string.classroom_you_name) else c.name, style = MaterialTheme.typography.labelLarge)
                                if (c.fromTeacher && !mine) Text("· " + stringResource(R.string.classroom_teacher), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.primary)
                                Spacer(Modifier.weight(1f))
                                Text(Formats.time(c.sentAt), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Text(c.text, style = MaterialTheme.typography.bodyLarge)
                        }
                    }
                }
            }
        }
        error?.let { ErrorMessage(it) }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(
                value = text,
                onValueChange = { text = it.take(Interactions.MAX_COMMENT_LENGTH) },
                placeholder = { Text(stringResource(R.string.classroom_comment_hint)) },
                maxLines = 4,
                shape = RoundedCornerShape(24.dp),
                modifier = Modifier.weight(1f),
            )
            val canSend = text.isNotBlank() && !sending
            IconButton(
                onClick = {
                    sending = true
                    error = null
                    scope.launch {
                        try {
                            onSend(text)
                            text = ""
                        } catch (e: ApiException) {
                            error = e
                        } finally {
                            sending = false
                        }
                    }
                },
                enabled = canSend,
                modifier = Modifier.size(52.dp).clip(CircleShape).background(if (canSend) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.surfaceVariant),
            ) {
                Icon(painterResource(R.drawable.ic_send), contentDescription = stringResource(R.string.classroom_send), tint = if (canSend) Color.White else MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}
