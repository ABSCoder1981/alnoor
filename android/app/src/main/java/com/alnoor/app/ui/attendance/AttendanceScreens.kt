package com.alnoor.app.ui.attendance

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.alnoor.app.R
import com.alnoor.app.data.api.ClassAttendanceItem
import com.alnoor.app.data.api.Paged
import com.alnoor.app.data.api.SessionAttendance
import com.alnoor.app.data.api.StudentAttendanceItem
import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.ui.common.Avatar
import com.alnoor.app.ui.common.EmptyNote
import com.alnoor.app.ui.common.Formats
import com.alnoor.app.ui.common.GlassCard
import com.alnoor.app.ui.common.InfoRow
import com.alnoor.app.ui.common.ScreenColumn
import com.alnoor.app.ui.common.ScreenHeader
import com.alnoor.app.ui.common.StatusPill
import com.alnoor.app.ui.common.Load
import com.alnoor.app.ui.common.LoadContent
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/** Loads one value for a read-only screen, with retry. */
class LoaderViewModel<T>(private val load: suspend () -> T) : ViewModel() {
    private val _state = MutableStateFlow<Load<T>>(Load.Loading)
    val state: StateFlow<Load<T>> = _state.asStateFlow()

    init {
        reload()
    }

    fun reload() {
        _state.value = Load.Loading
        viewModelScope.launch {
            _state.value = try {
                Load.Ready(load())
            } catch (e: ApiException) {
                Load.Failed(e)
            }
        }
    }
}

@Composable
private fun Page(title: String, onBack: () -> Unit, subtitle: String? = null, content: @Composable () -> Unit) {
    ScreenColumn {
        ScreenHeader(title = title, subtitle = subtitle, onBack = onBack)
        content()
    }
}

@Composable
private fun StatusBadge(present: Boolean) = StatusPill(
    stringResource(if (present) R.string.attendance_present else R.string.attendance_absent),
    container = if (present) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.errorContainer,
    content = if (present) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onErrorContainer,
)

/** Two big numbers side by side, e.g. present / absent. */
@Composable
private fun Totals(first: Pair<String, Int>, second: Pair<String, Int>) {
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        listOf(first to MaterialTheme.colorScheme.primary, second to MaterialTheme.colorScheme.error).forEach { (item, color) ->
            GlassCard(Modifier.weight(1f)) {
                Text(item.second.toString(), style = MaterialTheme.typography.headlineMedium, color = color)
                Text(item.first, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

/** Teacher: every enrolled student of one class session (FR-ATT-04). */
@Composable
fun SessionAttendanceScreen(viewModel: LoaderViewModel<SessionAttendance>, onBack: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val loaded = (state as? Load.Ready)?.value
    Page(stringResource(R.string.attendance_title), onBack, subtitle = loaded?.session?.classTitle) {
        LoadContent(state, onRetry = viewModel::reload) { data ->
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                val present = data.records.count { it.isPresent }
                GlassCard {
                    InfoRow(R.drawable.ic_event, Formats.localDateTime(data.session.startedAt), color = MaterialTheme.colorScheme.onSurface)
                    if (data.session.endReason == "Timeout") Text(stringResource(R.string.attendance_auto_ended), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Text(stringResource(R.string.attendance_rule), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Totals(stringResource(R.string.attendance_present) to present, stringResource(R.string.attendance_absent) to data.records.size - present)
                if (data.records.isEmpty()) EmptyNote(stringResource(R.string.attendance_no_students))
                data.records.forEach { r ->
                    GlassCard {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            Avatar(r.fullName)
                            Text(r.fullName, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                            StatusBadge(r.isPresent)
                        }
                        if (r.isConnected) InfoRow(R.drawable.ic_videocam, stringResource(R.string.attendance_in_class_now), color = MaterialTheme.colorScheme.primary)
                        if (r.connectionCount > 0) {
                            InfoRow(R.drawable.ic_event, stringResource(R.string.attendance_time, Formats.duration(r.durationSeconds)))
                            Text(stringResource(R.string.attendance_reconnects, maxOf(0, r.connectionCount - 1)), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }
    }
}

/** Teacher: past sessions of a class with counts; tap one for details. */
@Composable
fun ClassAttendanceScreen(viewModel: LoaderViewModel<Paged<ClassAttendanceItem>>, onOpenSession: (String) -> Unit, onBack: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    Page(stringResource(R.string.attendance_title), onBack) {
        LoadContent(state, onRetry = viewModel::reload) { page ->
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                if (page.items.isEmpty()) EmptyNote(stringResource(R.string.attendance_empty_class))
                page.items.forEach { s ->
                    GlassCard(onClick = { onOpenSession(s.sessionId) }, highlight = if (s.status == "Live") MaterialTheme.colorScheme.error else null) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                if (s.status == "Live") StatusPill(stringResource(R.string.attendance_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
                                Text(Formats.localDateTime(s.startedAt), style = MaterialTheme.typography.titleMedium)
                                InfoRow(R.drawable.ic_group, stringResource(R.string.attendance_summary, s.presentCount, s.absentCount))
                                if (s.endReason == "Timeout") Text(stringResource(R.string.attendance_auto_ended), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Icon(painterResource(R.drawable.ic_chevron_right), contentDescription = null, tint = MaterialTheme.colorScheme.primary)
                        }
                    }
                }
                if (page.totalCount > page.items.size) Text(stringResource(R.string.attendance_more_on_web), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

/** A student's history: their own (FR-ATT-05), or one student for their teacher. */
@Composable
fun StudentAttendanceScreen(viewModel: LoaderViewModel<Paged<StudentAttendanceItem>>, title: String, onBack: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    Page(title, onBack) {
        LoadContent(state, onRetry = viewModel::reload) { page ->
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                if (page.items.isEmpty()) {
                    EmptyNote(stringResource(R.string.attendance_empty_student))
                } else {
                    val attended = page.items.count { it.isPresent }
                    Totals(stringResource(R.string.attendance_present) to attended, stringResource(R.string.attendance_absent) to page.items.size - attended)
                }
                page.items.forEach { i ->
                    GlassCard {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            Column(Modifier.weight(1f)) {
                                Text(i.classTitle, style = MaterialTheme.typography.titleMedium)
                                Text(Formats.localDateTime(i.startedAt), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            StatusBadge(i.isPresent)
                        }
                        if (i.durationSeconds > 0) InfoRow(R.drawable.ic_event, stringResource(R.string.attendance_time, Formats.duration(i.durationSeconds)))
                    }
                }
                if (page.totalCount > page.items.size) Text(stringResource(R.string.attendance_more_on_web), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}
