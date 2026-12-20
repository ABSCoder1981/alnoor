package com.alnoor.app.ui.home

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import com.alnoor.app.reminder.ClassReminders
import com.alnoor.app.ui.common.Load
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.alnoor.app.BuildConfig
import com.alnoor.app.R
import com.alnoor.app.data.api.ClassSummary
import com.alnoor.app.data.api.TeacherCall
import com.alnoor.app.ui.classroom.ClassroomUiRules
import com.alnoor.app.data.auth.AuthUser
import com.alnoor.app.ui.common.ActionTile
import com.alnoor.app.ui.common.BrandMark
import com.alnoor.app.ui.common.EmptyNote
import com.alnoor.app.ui.common.ErrorMessage
import com.alnoor.app.ui.common.GlassCard
import com.alnoor.app.ui.common.HeroCard
import com.alnoor.app.ui.common.GoldButton
import com.alnoor.app.ui.common.OnDarkOutlinedButton
import com.alnoor.app.ui.common.InfoRow
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.SecondaryButton
import com.alnoor.app.ui.common.SectionTitle
import com.alnoor.app.ui.common.StatusPill
import com.alnoor.app.ui.common.Formats
import com.alnoor.app.ui.common.LoadContent
import kotlinx.coroutines.delay

/** Teacher and student dashboards (PRD 11.2 screens 3–4). */
@Composable
fun HomeScreen(
    user: AuthUser,
    viewModel: HomeViewModel,
    onOpenClass: (String) -> Unit,
    onOpenClassroom: (sessionId: String, classTitle: String) -> Unit,
    onNavigate: (String) -> Unit,
    onSignOut: () -> Unit,
) {
    val classes by viewModel.classes.collectAsStateWithLifecycle()
    val starting by viewModel.starting.collectAsStateWithLifecycle()
    val calling by viewModel.calling.collectAsStateWithLifecycle()
    val actionError by viewModel.actionError.collectAsStateWithLifecycle()

    // Refresh every 10 s while the screen is visible so "Join" appears soon after the teacher starts (FR-SES-05, US-14).
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            viewModel.load(quiet = viewModel.classes.value !is com.alnoor.app.ui.common.Load.Loading)
            while (true) {
                delay(10_000)
                viewModel.load(quiet = true)
            }
        }
    }

    ReminderSetup(classes)

    // Fills the phone's height (owner request 2026-12-11): big logo and greeting on top, shortcuts, then the classes and
    // Sign out pushed down into the space below. With many classes it scrolls as usual.
    BoxWithConstraints(Modifier.fillMaxSize()) {
    val screenHeight = maxHeight
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 12.dp)) {
    Column(Modifier.fillMaxWidth().heightIn(min = screenHeight - 24.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
        HomeHeader(user)

        actionError?.let { ErrorMessage(it) }

        // Shortcuts as big tiles, two per row; a last single one fills its row.
        val tiles = buildList {
            if (user.isTeacher) {
                add(Triple(R.string.nav_classes, R.drawable.ic_school, "classes"))
                add(Triple(R.string.nav_students, R.drawable.ic_group, "students"))
                add(Triple(R.string.nav_new_class, R.drawable.ic_add, "classes/new"))
            } else {
                add(Triple(R.string.lessons_mine, R.drawable.ic_school, "lessons/${user.id}?name="))
                add(Triple(R.string.attendance_my, R.drawable.ic_check_circle, "attendance/student/${user.id}?name="))
            }
            add(Triple(R.string.home_change_password, R.drawable.ic_lock, "account/password"))
        }
        tiles.chunked(2).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                row.forEach { (label, icon, route) -> ActionTile(stringResource(label), icon, onClick = { onNavigate(route) }, modifier = Modifier.weight(1f)) }
            }
        }

        Spacer(Modifier.weight(1f))
        SectionTitle(stringResource(R.string.home_your_classes))
        LoadContent(classes, onRetry = { viewModel.load() }) { list ->
            if (list.isEmpty()) {
                EmptyNote(stringResource(if (user.isTeacher) R.string.empty_classes_teacher else R.string.empty_classes_student))
            }
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                // Live classes first.
                list.sortedWith(compareByDescending<ClassSummary> { it.liveSessionId != null }.thenBy { it.nextOccurrences.firstOrNull() ?: "9999" })
                    .forEachIndexed { index, cls ->
                        ClassCard(
                            cls = cls,
                            hero = index == 0,
                            isTeacher = user.isTeacher,
                            starting = starting == cls.id,
                            calling = calling,
                            onOpen = { onOpenClass(cls.id) },
                            onJoin = { sessionId -> onOpenClassroom(sessionId, cls.title) },
                            onStart = { viewModel.start(cls.id) { s -> onOpenClassroom(s.id, cls.title) } },
                            onCallTeacher = { viewModel.callTeacher(cls.id) },
                        )
                    }
            }
        }

        if (BuildConfig.DEBUG) {
            TextButton(onClick = { onNavigate("dev/livekit") }, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.home_livekit_test)) }
        }
        SecondaryButton(stringResource(R.string.home_sign_out), onClick = onSignOut, icon = R.drawable.ic_logout, modifier = Modifier.fillMaxWidth())
    }
    }
    }
}

/** Keeps the class reminders in step with the loaded classes and asks once for the notification permission. */
@Composable
private fun ReminderSetup(classes: Load<List<ClassSummary>>) {
    val context = LocalContext.current
    val list = (classes as? Load.Ready)?.value
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }
    var asked by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(list) {
        if (list == null) return@LaunchedEffect
        ClassReminders.update(context.applicationContext, list)
        if (!asked && Build.VERSION.SDK_INT >= 33 && list.isNotEmpty() &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            asked = true
            ask.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
    }
}

/** The big ALNoor logo, the greeting and the role, centred at the top of the home screen. */
@Composable
private fun HomeHeader(user: AuthUser) {
    Column(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        BrandMark(size = 132.dp, description = stringResource(R.string.app_name))
        Text(
            stringResource(R.string.home_hello, user.fullName.substringBefore(' ')),
            style = MaterialTheme.typography.headlineSmall,
            color = MaterialTheme.colorScheme.onBackground,
            textAlign = TextAlign.Center,
            modifier = Modifier.semantics { heading() },
        )
        StatusPill(
            stringResource(if (user.isTeacher) R.string.home_role_teacher else R.string.home_role_student),
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
        )
    }
}

@Composable
private fun ClassCard(
    cls: ClassSummary,
    hero: Boolean,
    isTeacher: Boolean,
    starting: Boolean,
    calling: Boolean,
    onOpen: () -> Unit,
    onJoin: (String) -> Unit,
    onStart: () -> Unit,
    onCallTeacher: () -> Unit,
) {
    val live = cls.liveSessionId
    if (hero) {
        HeroClassCard(cls, live, isTeacher, starting, calling, onOpen, onJoin, onStart, onCallTeacher)
        return
    }
    GlassCard(onClick = onOpen, highlight = if (live != null) MaterialTheme.colorScheme.error else null) {
        if (live != null) StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
        Text(cls.title, style = MaterialTheme.typography.titleLarge)
        cls.nextLesson?.let { InfoRow(R.drawable.ic_school, stringResource(R.string.class_next_lesson_line, it), color = MaterialTheme.colorScheme.primary) }
        if (live == null) {
            InfoRow(R.drawable.ic_event, cls.nextOccurrences.firstOrNull()?.let { stringResource(R.string.home_next, Formats.localDateTime(it)) } ?: stringResource(R.string.home_no_schedule))
        }
        if (isTeacher) InfoRow(R.drawable.ic_group, pluralStringResource(R.plurals.students_count, cls.studentCount, cls.studentCount))

        when {
            live != null -> PrimaryButton(
                stringResource(if (isTeacher) R.string.home_return_to_class else R.string.home_join),
                onClick = { onJoin(live) },
                icon = R.drawable.ic_play,
                large = true,
                modifier = Modifier.fillMaxWidth(),
            )
            isTeacher -> PrimaryButton(
                stringResource(if (starting) R.string.home_starting else R.string.home_start),
                onClick = onStart,
                enabled = !starting,
                icon = R.drawable.ic_play,
                modifier = Modifier.fillMaxWidth(),
            )
            else -> {
                Text(stringResource(R.string.home_waiting), color = MaterialTheme.colorScheme.onSurfaceVariant)
                cls.teacherCall?.let { call ->
                    if (call.state != "NotNow") {
                        PrimaryButton(stringResource(R.string.call_teacher), onClick = onCallTeacher, enabled = call.canRing && !calling, icon = R.drawable.ic_bell, modifier = Modifier.fillMaxWidth())
                    }
                    TeacherCallNote(call, MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
        SecondaryButton(stringResource(R.string.home_open_class), onClick = onOpen, icon = R.drawable.ic_chevron_right, modifier = Modifier.fillMaxWidth())
    }
}

/** The first class (live, else the next one) as the emerald hero card. */
@Composable
private fun HeroClassCard(
    cls: ClassSummary,
    live: String?,
    isTeacher: Boolean,
    starting: Boolean,
    calling: Boolean,
    onOpen: () -> Unit,
    onJoin: (String) -> Unit,
    onStart: () -> Unit,
    onCallTeacher: () -> Unit,
) {
    val soft = Color.White.copy(alpha = 0.8f)
    HeroCard(onClick = onOpen) {
        if (live != null) {
            StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
        } else {
            Text(stringResource(R.string.home_next_class), style = MaterialTheme.typography.labelLarge, color = soft)
        }
        Text(cls.title, style = MaterialTheme.typography.headlineSmall, color = Color.White)
        cls.nextLesson?.let { InfoRow(R.drawable.ic_school, stringResource(R.string.class_next_lesson_line, it), color = Color.White) }
        if (live == null) {
            InfoRow(R.drawable.ic_event, cls.nextOccurrences.firstOrNull()?.let { stringResource(R.string.home_next, Formats.localDateTime(it)) } ?: stringResource(R.string.home_no_schedule), color = soft)
        }
        if (isTeacher) InfoRow(R.drawable.ic_group, pluralStringResource(R.plurals.students_count, cls.studentCount, cls.studentCount), color = soft)
        when {
            live != null -> GoldButton(stringResource(if (isTeacher) R.string.home_return_to_class else R.string.home_join), onClick = { onJoin(live) }, icon = R.drawable.ic_play, modifier = Modifier.fillMaxWidth())
            isTeacher -> GoldButton(stringResource(if (starting) R.string.home_starting else R.string.home_start), onClick = onStart, enabled = !starting, icon = R.drawable.ic_play, modifier = Modifier.fillMaxWidth())
            else -> {
                Text(stringResource(R.string.home_waiting), color = soft)
                cls.teacherCall?.let { call ->
                    if (call.state != "NotNow") {
                        GoldButton(stringResource(R.string.call_teacher), onClick = onCallTeacher, enabled = call.canRing && !calling, icon = R.drawable.ic_bell, modifier = Modifier.fillMaxWidth())
                    }
                    TeacherCallNote(call, soft)
                }
            }
        }
        OnDarkOutlinedButton(stringResource(R.string.home_open_class), onClick = onOpen, icon = R.drawable.ic_chevron_right, modifier = Modifier.fillMaxWidth())
    }
}

/** Why "Remind teacher" can or cannot be tapped now (PRD FR-NTF-04). */
@Composable
private fun TeacherCallNote(call: TeacherCall, color: Color) {
    val text = when (call.state) {
        "NotNow" -> stringResource(R.string.call_teacher_not_now)
        "ClassHeld" -> stringResource(R.string.call_teacher_held)
        "NoPhone" -> stringResource(R.string.call_teacher_no_phone)
        "LimitReached" -> stringResource(R.string.call_teacher_limit)
        "TeacherBusy" -> stringResource(R.string.call_teacher_busy)
        "Wait" -> stringResource(R.string.call_teacher_wait, ClassroomUiRules.waitMinutes(call.waitSeconds))
        else -> stringResource(R.string.call_teacher_explain)
    }
    Text(text, style = MaterialTheme.typography.bodySmall, color = color, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
}
