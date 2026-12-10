package com.alnoor.app.ui.home

import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.alnoor.app.BuildConfig
import com.alnoor.app.R
import com.alnoor.app.data.api.ClassSummary
import com.alnoor.app.data.auth.AuthUser
import com.alnoor.app.ui.common.ActionTile
import com.alnoor.app.ui.common.EmptyNote
import com.alnoor.app.ui.common.ErrorMessage
import com.alnoor.app.ui.common.GlassCard
import com.alnoor.app.ui.common.HeroCard
import com.alnoor.app.ui.common.LightButton
import com.alnoor.app.ui.common.OnDarkOutlinedButton
import com.alnoor.app.ui.common.InfoRow
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.ScreenColumn
import com.alnoor.app.ui.common.ScreenHeader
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

    ScreenColumn {
        ScreenHeader(
            title = stringResource(R.string.home_hello, user.fullName.substringBefore(' ')),
            subtitle = stringResource(if (user.isTeacher) R.string.home_role_teacher else R.string.home_role_student),
        )

        actionError?.let { ErrorMessage(it) }

        // Shortcuts as big tiles (two per row).
        val tiles = buildList {
            if (user.isTeacher) {
                add(Triple(R.string.nav_classes, R.drawable.ic_school, "classes"))
                add(Triple(R.string.nav_students, R.drawable.ic_group, "students"))
                add(Triple(R.string.nav_new_class, R.drawable.ic_add, "classes/new"))
            } else {
                add(Triple(R.string.attendance_my, R.drawable.ic_check_circle, "attendance/student/${user.id}?name="))
            }
            add(Triple(R.string.home_change_password, R.drawable.ic_lock, "account/password"))
        }
        tiles.chunked(2).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                row.forEach { (label, icon, route) -> ActionTile(stringResource(label), icon, onClick = { onNavigate(route) }, modifier = Modifier.weight(1f)) }
                if (row.size == 1) Spacer(Modifier.weight(1f))
            }
        }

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
                            onOpen = { onOpenClass(cls.id) },
                            onJoin = { sessionId -> onOpenClassroom(sessionId, cls.title) },
                            onStart = { viewModel.start(cls.id) { s -> onOpenClassroom(s.id, cls.title) } },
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

@Composable
private fun ClassCard(
    cls: ClassSummary,
    hero: Boolean,
    isTeacher: Boolean,
    starting: Boolean,
    onOpen: () -> Unit,
    onJoin: (String) -> Unit,
    onStart: () -> Unit,
) {
    val live = cls.liveSessionId
    if (hero) {
        HeroClassCard(cls, live, isTeacher, starting, onOpen, onJoin, onStart)
        return
    }
    GlassCard(onClick = onOpen, highlight = if (live != null) MaterialTheme.colorScheme.error else null) {
        if (live != null) StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
        Text(cls.title, style = MaterialTheme.typography.titleLarge)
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
            else -> Text(stringResource(R.string.home_waiting), color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        SecondaryButton(stringResource(R.string.home_open_class), onClick = onOpen, icon = R.drawable.ic_chevron_right, modifier = Modifier.fillMaxWidth())
    }
}

/** The first class (live, else the next one) as the navy hero card of the theme. */
@Composable
private fun HeroClassCard(
    cls: ClassSummary,
    live: String?,
    isTeacher: Boolean,
    starting: Boolean,
    onOpen: () -> Unit,
    onJoin: (String) -> Unit,
    onStart: () -> Unit,
) {
    val soft = Color.White.copy(alpha = 0.8f)
    HeroCard(onClick = onOpen) {
        if (live != null) {
            StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
        } else {
            Text(stringResource(R.string.home_next_class), style = MaterialTheme.typography.labelLarge, color = soft)
        }
        Text(cls.title, style = MaterialTheme.typography.headlineSmall, color = Color.White)
        if (live == null) {
            InfoRow(R.drawable.ic_event, cls.nextOccurrences.firstOrNull()?.let { stringResource(R.string.home_next, Formats.localDateTime(it)) } ?: stringResource(R.string.home_no_schedule), color = soft)
        }
        if (isTeacher) InfoRow(R.drawable.ic_group, pluralStringResource(R.plurals.students_count, cls.studentCount, cls.studentCount), color = soft)
        when {
            live != null -> LightButton(stringResource(if (isTeacher) R.string.home_return_to_class else R.string.home_join), onClick = { onJoin(live) }, icon = R.drawable.ic_play, modifier = Modifier.fillMaxWidth())
            isTeacher -> LightButton(stringResource(if (starting) R.string.home_starting else R.string.home_start), onClick = onStart, enabled = !starting, icon = R.drawable.ic_play, modifier = Modifier.fillMaxWidth())
            else -> Text(stringResource(R.string.home_waiting), color = soft)
        }
        OnDarkOutlinedButton(stringResource(R.string.home_open_class), onClick = onOpen, icon = R.drawable.ic_chevron_right, modifier = Modifier.fillMaxWidth())
    }
}
