package com.alnoor.app.ui.lessons

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.alnoor.app.R
import com.alnoor.app.data.api.AlNoorApi
import com.alnoor.app.data.api.LessonNote
import com.alnoor.app.data.api.SaveLessonNoteRequest
import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.ui.common.ConfirmDialog
import com.alnoor.app.ui.common.EmptyNote
import com.alnoor.app.ui.common.ErrorMessage
import com.alnoor.app.ui.common.Formats
import com.alnoor.app.ui.common.GlassCard
import com.alnoor.app.ui.common.Load
import com.alnoor.app.ui.common.LoadContent
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.ScreenColumn
import com.alnoor.app.ui.common.ScreenHeader
import com.alnoor.app.ui.common.SecondaryButton
import com.alnoor.app.ui.common.SectionTitle
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/** Lesson progress of one student (owner request 2026-12-14). Teachers add and delete notes; students read them. */
class LessonsViewModel(private val api: AlNoorApi, private val studentId: String) : ViewModel() {
    private val _notes = MutableStateFlow<Load<List<LessonNote>>>(Load.Loading)
    val notes: StateFlow<Load<List<LessonNote>>> = _notes.asStateFlow()

    private val _busy = MutableStateFlow(false)
    val busy: StateFlow<Boolean> = _busy.asStateFlow()

    private val _error = MutableStateFlow<ApiException?>(null)
    val error: StateFlow<ApiException?> = _error.asStateFlow()

    init {
        load()
    }

    fun load() {
        viewModelScope.launch {
            _notes.value = try {
                Load.Ready(api.require { lessons(studentId) })
            } catch (e: ApiException) {
                Load.Failed(e)
            }
        }
    }

    private fun act(block: suspend () -> Unit) {
        _busy.value = true
        _error.value = null
        viewModelScope.launch {
            try {
                block()
                load()
            } catch (e: ApiException) {
                _error.value = e
            } finally {
                _busy.value = false
            }
        }
    }

    fun add(request: SaveLessonNoteRequest, onSaved: () -> Unit) = act {
        api.call { addLesson(studentId, request) }
        onSaved()
    }

    fun delete(noteId: String) = act { api.call { deleteLesson(studentId, noteId) } }
}

@Composable
fun LessonsScreen(viewModel: LessonsViewModel, isTeacher: Boolean, studentName: String, onBack: () -> Unit) {
    val notes by viewModel.notes.collectAsStateWithLifecycle()
    val busy by viewModel.busy.collectAsStateWithLifecycle()
    val error by viewModel.error.collectAsStateWithLifecycle()
    var deleting by remember { mutableStateOf<String?>(null) }

    ScreenColumn {
        ScreenHeader(
            title = stringResource(if (isTeacher) R.string.lessons_title else R.string.lessons_mine),
            subtitle = studentName.ifBlank { null },
            onBack = onBack,
        )
        error?.let { ErrorMessage(it) }
        if (isTeacher) AddNote(busy, onAdd = viewModel::add)
        LoadContent(notes, onRetry = viewModel::load) { list ->
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                if (list.isEmpty()) EmptyNote(stringResource(R.string.lessons_empty))
                list.forEach { n ->
                    GlassCard {
                        Text(Surahs.title(n.surah, n.ayahFrom, n.ayahTo), style = MaterialTheme.typography.titleMedium)
                        n.remarks?.let { Text(it, style = MaterialTheme.typography.bodyLarge) }
                        Text("${Formats.localDateTime(n.createdAt)} · ${n.teacherName}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        if (isTeacher) SecondaryButton(stringResource(R.string.lessons_delete), onClick = { deleting = n.id }, danger = true, icon = R.drawable.ic_close)
                    }
                }
            }
        }
    }

    deleting?.let { id ->
        ConfirmDialog(
            title = stringResource(R.string.lessons_delete_title),
            body = stringResource(R.string.lessons_delete_body),
            confirmLabel = stringResource(R.string.lessons_delete),
            danger = true,
            onConfirm = { viewModel.delete(id); deleting = null },
            onDismiss = { deleting = null },
        )
    }
}

@Composable
private fun AddNote(busy: Boolean, onAdd: (SaveLessonNoteRequest, () -> Unit) -> Unit) {
    var surah by rememberSaveable { mutableIntStateOf(1) }
    var from by rememberSaveable { mutableStateOf("") }
    var to by rememberSaveable { mutableStateOf("") }
    var remarks by rememberSaveable { mutableStateOf("") }
    var invalid by rememberSaveable { mutableStateOf(false) }
    var open by remember { mutableStateOf(false) }

    GlassCard {
        SectionTitle(stringResource(R.string.lessons_add))
        Box(Modifier.fillMaxWidth()) {
            SecondaryButton("$surah. ${Surahs.names[surah - 1]}", onClick = { open = true }, modifier = Modifier.fillMaxWidth())
            DropdownMenu(expanded = open, onDismissRequest = { open = false }, modifier = Modifier.heightIn(max = 360.dp)) {
                Surahs.names.forEachIndexed { i, name ->
                    DropdownMenuItem(text = { Text("${i + 1}. $name") }, modifier = Modifier.heightIn(min = 48.dp), onClick = { surah = i + 1; open = false })
                }
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            val number = KeyboardOptions(keyboardType = KeyboardType.Number)
            OutlinedTextField(from, { from = it.filter(Char::isDigit).take(3) }, label = { Text(stringResource(R.string.lessons_from)) }, singleLine = true, keyboardOptions = number, modifier = Modifier.weight(1f))
            OutlinedTextField(to, { to = it.filter(Char::isDigit).take(3) }, label = { Text(stringResource(R.string.lessons_to)) }, singleLine = true, keyboardOptions = number, modifier = Modifier.weight(1f))
        }
        OutlinedTextField(remarks, { remarks = it.take(500) }, label = { Text(stringResource(R.string.lessons_remarks)) }, modifier = Modifier.fillMaxWidth(), maxLines = 4)
        if (invalid) Text(stringResource(R.string.lessons_invalid), color = MaterialTheme.colorScheme.error)
        PrimaryButton(
            stringResource(R.string.lessons_save),
            onClick = {
                val first = from.toIntOrNull()
                val last = to.toIntOrNull()
                invalid = !LessonRules.validRange(first, last)
                if (!invalid) {
                    onAdd(SaveLessonNoteRequest(surah, first, last, remarks.trim().ifEmpty { null })) { from = ""; to = ""; remarks = "" }
                }
            },
            enabled = !busy,
            icon = R.drawable.ic_check_circle,
            modifier = Modifier.fillMaxWidth(),
        )
    }
}
