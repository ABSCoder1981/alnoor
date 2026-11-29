package com.alnoor.app.ui.attendance

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Card
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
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
import com.alnoor.app.ui.common.Formats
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
private fun Page(title: String, onBack: () -> Unit, content: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        TextButton(onClick = onBack, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.back)) }
        Text(title, style = MaterialTheme.typography.headlineSmall)
        content()
    }
}

@Composable
private fun StatusText(present: Boolean) = Text(
    stringResource(if (present) R.string.attendance_present else R.string.attendance_absent),
    color = if (present) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
    fontWeight = FontWeight.SemiBold,
)

/** Teacher: every enrolled student of one class session (FR-ATT-04). */
@Composable
fun SessionAttendanceScreen(viewModel: LoaderViewModel<SessionAttendance>, onBack: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    Page(stringResource(R.string.attendance_title), onBack) {
        LoadContent(state, onRetry = viewModel::reload) { data ->
            val present = data.records.count { it.isPresent }
            Text(data.session.classTitle, fontWeight = FontWeight.SemiBold)
            Text(Formats.localDateTime(data.session.startedAt), style = MaterialTheme.typography.bodySmall)
            if (data.session.endReason == "Timeout") Text(stringResource(R.string.attendance_auto_ended), style = MaterialTheme.typography.bodySmall)
            Text(stringResource(R.string.attendance_summary, present, data.records.size - present))
            Text(stringResource(R.string.attendance_rule), style = MaterialTheme.typography.bodySmall)
            if (data.records.isEmpty()) Text(stringResource(R.string.attendance_no_students))
            data.records.forEach { r ->
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(r.fullName, fontWeight = FontWeight.SemiBold)
                        StatusText(r.isPresent)
                        if (r.isConnected) Text(stringResource(R.string.attendance_in_class_now))
                        if (r.connectionCount > 0) {
                            Text(stringResource(R.string.attendance_time, Formats.duration(r.durationSeconds)))
                            Text(stringResource(R.string.attendance_reconnects, maxOf(0, r.connectionCount - 1)), style = MaterialTheme.typography.bodySmall)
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
            if (page.items.isEmpty()) Text(stringResource(R.string.attendance_empty_class))
            page.items.forEach { s ->
                Card(onClick = { onOpenSession(s.sessionId) }, modifier = Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp).heightIn(min = 48.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(Formats.localDateTime(s.startedAt), fontWeight = FontWeight.SemiBold)
                        Text(stringResource(R.string.attendance_summary, s.presentCount, s.absentCount))
                        if (s.status == "Live") Text(stringResource(R.string.attendance_live_now), color = MaterialTheme.colorScheme.error)
                        if (s.endReason == "Timeout") Text(stringResource(R.string.attendance_auto_ended), style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            if (page.totalCount > page.items.size) Text(stringResource(R.string.attendance_more_on_web), style = MaterialTheme.typography.bodySmall)
        }
    }
}

/** A student's history: their own (FR-ATT-05), or one student for their teacher. */
@Composable
fun StudentAttendanceScreen(viewModel: LoaderViewModel<Paged<StudentAttendanceItem>>, title: String, onBack: () -> Unit) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    Page(title, onBack) {
        LoadContent(state, onRetry = viewModel::reload) { page ->
            if (page.items.isEmpty()) {
                Text(stringResource(R.string.attendance_empty_student))
            } else {
                Text(stringResource(R.string.attendance_attended, page.items.count { it.isPresent }, page.items.size))
            }
            page.items.forEach { i ->
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(i.classTitle, fontWeight = FontWeight.SemiBold)
                        Text(Formats.localDateTime(i.startedAt), style = MaterialTheme.typography.bodySmall)
                        StatusText(i.isPresent)
                        if (i.durationSeconds > 0) Text(stringResource(R.string.attendance_time, Formats.duration(i.durationSeconds)))
                    }
                }
            }
            if (page.totalCount > page.items.size) Text(stringResource(R.string.attendance_more_on_web), style = MaterialTheme.typography.bodySmall)
        }
    }
}
