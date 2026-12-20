package com.alnoor.app.ui.classes

import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedIconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.alnoor.app.R
import com.alnoor.app.data.api.ClassSummary
import com.alnoor.app.ui.common.Avatar
import com.alnoor.app.ui.common.ConfirmDialog
import com.alnoor.app.ui.common.EmptyNote
import com.alnoor.app.ui.common.ErrorMessage
import com.alnoor.app.ui.common.Formats
import com.alnoor.app.ui.common.GlassCard
import com.alnoor.app.ui.common.InfoRow
import com.alnoor.app.ui.common.Load
import com.alnoor.app.ui.common.LoadContent
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.ScreenColumn
import com.alnoor.app.ui.common.ScreenHeader
import com.alnoor.app.ui.common.SecondaryButton
import com.alnoor.app.ui.common.SectionTitle
import com.alnoor.app.ui.common.StatusPill
import com.alnoor.app.ui.common.TonalButton

/** Class details (PRD 11.2 screen 6) for both roles. */
@Composable
fun ClassDetailScreen(
    viewModel: ClassDetailViewModel,
    isTeacher: Boolean,
    onEdit: (String) -> Unit,
    onOpenClassroom: (sessionId: String, classTitle: String) -> Unit,
    onAttendance: (classId: String) -> Unit,
    onBack: () -> Unit,
) {
    val cls by viewModel.cls.collectAsStateWithLifecycle()
    val students by viewModel.students.collectAsStateWithLifecycle()
    val busy by viewModel.busy.collectAsStateWithLifecycle()
    val error by viewModel.error.collectAsStateWithLifecycle()
    val days = stringArrayResource(R.array.day_names)
    var removing by remember { mutableStateOf<Pair<String, String>?>(null) }
    var archiveOpen by remember { mutableStateOf(false) }
    var addOpen by remember { mutableStateOf(false) }

    ScreenColumn {
        val loaded = (cls as? Load.Ready)?.value
        ScreenHeader(
            title = loaded?.title ?: stringResource(R.string.nav_classes),
            subtitle = loaded?.let { if (!it.isActive) stringResource(R.string.class_archived) else it.description },
            onBack = onBack,
        )
        LoadContent(cls, onRetry = viewModel::load) { c ->
            Column(verticalArrangement = Arrangement.spacedBy(14.dp)) {
                val live = c.liveSessionId
                // The main action: join or start the class.
                GlassCard(highlight = if (live != null) MaterialTheme.colorScheme.error else null) {
                    when {
                        live != null -> {
                            StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
                            PrimaryButton(
                                stringResource(if (isTeacher) R.string.home_return_to_class else R.string.home_join),
                                onClick = { onOpenClassroom(live, c.title) },
                                icon = R.drawable.ic_play,
                                large = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }
                        isTeacher && c.isActive -> PrimaryButton(
                            stringResource(if (busy) R.string.home_starting else R.string.home_start),
                            onClick = { viewModel.start { s -> onOpenClassroom(s.id, c.title) } },
                            enabled = !busy,
                            icon = R.drawable.ic_play,
                            large = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        !isTeacher -> Text(stringResource(R.string.home_waiting), color = MaterialTheme.colorScheme.onSurfaceVariant)
                        else -> Text(stringResource(R.string.class_archived), color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    error?.let { ErrorMessage(it) }
                }

                GlassCard {
                    SectionTitle(stringResource(R.string.class_schedule))
                    if (c.schedule.isEmpty()) Text(stringResource(R.string.class_no_schedule), color = MaterialTheme.colorScheme.onSurfaceVariant)
                    c.schedule.forEach { s -> InfoRow(R.drawable.ic_event, "${days[s.dayOfWeek]} ${s.startTimeLocal} (${s.durationMinutes} min)", color = MaterialTheme.colorScheme.onSurface) }
                    c.nextOccurrences.take(3).forEach { Text(stringResource(R.string.home_next, Formats.localDateTime(it)), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(start = 26.dp)) }
                    Text(stringResource(R.string.class_time_zone, c.timeZoneId), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }

                NextLessonCard(c.nextLesson, isTeacher, busy, onSave = viewModel::setNextLesson)

                if (isTeacher) {
                    val enrolled = c.students.orEmpty().filter { it.enrollmentStatus == "Active" }
                    GlassCard {
                        SectionTitle(stringResource(R.string.class_students_title, enrolled.size, MAX_STUDENTS))
                        if (enrolled.isEmpty()) Text(stringResource(R.string.class_no_students), color = MaterialTheme.colorScheme.onSurfaceVariant)
                        enrolled.forEachIndexed { i, s ->
                            if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                            val caller = s.id == c.callerStudentId
                            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                                Avatar(s.fullName)
                                Text(s.fullName, modifier = Modifier.weight(1f))
                                if (caller) StatusPill(stringResource(R.string.class_caller), MaterialTheme.colorScheme.primary, MaterialTheme.colorScheme.onPrimary)
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                                SecondaryButton(
                                    stringResource(if (caller) R.string.class_caller_stop else R.string.class_caller_allow),
                                    onClick = { viewModel.setCaller(if (caller) null else s.id) },
                                    enabled = !busy,
                                    modifier = Modifier.weight(1f),
                                )
                                SecondaryButton(stringResource(R.string.remove), onClick = { removing = s.id to s.fullName }, danger = true, modifier = Modifier.weight(1f))
                            }
                        }
                        if (enrolled.isNotEmpty()) Text(stringResource(R.string.class_caller_explain), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        if (c.callerStudentId != null && c.schedule.isEmpty()) Text(stringResource(R.string.class_caller_no_schedule), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                        TonalButton(
                            stringResource(if (enrolled.size < MAX_STUDENTS) R.string.class_add_students else R.string.class_full),
                            onClick = { addOpen = true },
                            enabled = enrolled.size < MAX_STUDENTS && !busy,
                            icon = R.drawable.ic_person_add,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }

                    GlassCard {
                        // Two equal buttons side by side, then the risky action on its own full-width row.
                        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            SecondaryButton(stringResource(R.string.edit), onClick = { onEdit(c.id) }, icon = R.drawable.ic_edit, modifier = Modifier.weight(1f))
                            SecondaryButton(stringResource(R.string.attendance_open), onClick = { onAttendance(c.id) }, icon = R.drawable.ic_check_circle, modifier = Modifier.weight(1f))
                        }
                        SecondaryButton(
                            stringResource(if (c.isActive) R.string.class_archive else R.string.class_reactivate),
                            onClick = { archiveOpen = true },
                            icon = if (c.isActive) R.drawable.ic_archive else R.drawable.ic_refresh,
                            danger = c.isActive,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }

                    if (addOpen) {
                        val enrolledIds = enrolled.map { it.id }.toSet()
                        AddStudentsDialog(
                            available = students.filter { it.isActive && it.id !in enrolledIds }.map { it.id to it.fullName },
                            places = MAX_STUDENTS - enrolled.size,
                            onAdd = { ids -> viewModel.enroll(ids); addOpen = false },
                            onDismiss = { addOpen = false },
                        )
                    }
                    if (archiveOpen) {
                        ConfirmDialog(
                            title = stringResource(if (c.isActive) R.string.class_archive else R.string.class_reactivate),
                            body = if (c.isActive) stringResource(R.string.class_archive_confirm) else null,
                            confirmLabel = stringResource(if (c.isActive) R.string.class_archive else R.string.class_reactivate),
                            danger = c.isActive,
                            onConfirm = { viewModel.setActive(c, !c.isActive); archiveOpen = false },
                            onDismiss = { archiveOpen = false },
                        )
                    }
                }
            }
        }
    }

    removing?.let { (id, name) ->
        ConfirmDialog(
            title = stringResource(R.string.class_remove_student_title, name),
            body = stringResource(R.string.class_remove_student_body),
            confirmLabel = stringResource(R.string.remove),
            danger = true,
            onConfirm = { viewModel.unenroll(id); removing = null },
            onDismiss = { removing = null },
        )
    }
}

/** Homework note (owner request 2026-12-14): the teacher writes it; students only see it when there is one. */
@Composable
private fun NextLessonCard(note: String?, isTeacher: Boolean, busy: Boolean, onSave: (String) -> Unit) {
    if (!isTeacher && note == null) return
    GlassCard {
        SectionTitle(stringResource(R.string.class_next_lesson))
        if (!isTeacher) {
            Text(note.orEmpty(), style = MaterialTheme.typography.bodyLarge)
        } else {
            var text by rememberSaveable(note) { mutableStateOf(note.orEmpty()) }
            OutlinedTextField(text, { text = it.take(300) }, label = { Text(stringResource(R.string.class_next_lesson_hint)) }, modifier = Modifier.fillMaxWidth(), maxLines = 4)
            SecondaryButton(
                stringResource(R.string.class_next_lesson_save),
                onClick = { onSave(text.trim()) },
                enabled = !busy && text.trim() != note.orEmpty(),
                icon = R.drawable.ic_check_circle,
                modifier = Modifier.fillMaxWidth(),
            )
        }
    }
}

@Composable
private fun AddStudentsDialog(available: List<Pair<String, String>>, places: Int, onAdd: (List<String>) -> Unit, onDismiss: () -> Unit) {
    val selected = remember { mutableStateListOf<String>() }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.class_add_students)) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                if (available.isEmpty()) Text(stringResource(R.string.class_no_available))
                available.forEach { (id, name) ->
                    val checked = id in selected
                    val enabled = checked || selected.size < places
                    Row(
                        Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(
                            value = checked, enabled = enabled, role = Role.Checkbox,
                            onValueChange = { if (it) selected.add(id) else selected.remove(id) },
                        ),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Checkbox(checked = checked, onCheckedChange = null, enabled = enabled)
                        Text(name)
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = { onAdd(selected.toList()) }, enabled = selected.isNotEmpty(), modifier = Modifier.heightIn(min = 48.dp)) {
                Text(stringResource(R.string.class_add_selected))
            }
        },
        dismissButton = { TextButton(onClick = onDismiss, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.cancel)) } },
    )
}

/** Teacher's class list (PRD 11.2 screen 5). */
@Composable
fun ClassListScreen(classes: Load<List<ClassSummary>>, onRetry: () -> Unit, onOpen: (String) -> Unit, onNew: () -> Unit, onBack: () -> Unit) {
    val days = stringArrayResource(R.array.day_names)
    ScreenColumn {
        ScreenHeader(title = stringResource(R.string.nav_classes), onBack = onBack)
        PrimaryButton(stringResource(R.string.nav_new_class), onClick = onNew, icon = R.drawable.ic_add, modifier = Modifier.fillMaxWidth())
        LoadContent(classes, onRetry) { list ->
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                if (list.isEmpty()) EmptyNote(stringResource(R.string.empty_classes_teacher))
                list.forEach { c ->
                    GlassCard(onClick = { onOpen(c.id) }, highlight = if (c.liveSessionId != null) MaterialTheme.colorScheme.error else null) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                if (c.liveSessionId != null) StatusPill(stringResource(R.string.home_live_now), MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError)
                                Text(c.title, style = MaterialTheme.typography.titleMedium)
                                InfoRow(
                                    R.drawable.ic_event,
                                    c.schedule.joinToString { "${days[it.dayOfWeek].take(3)} ${it.startTimeLocal}" }.ifEmpty { stringResource(R.string.home_no_schedule) },
                                )
                            }
                            Icon(painterResource(R.drawable.ic_chevron_right), contentDescription = null, tint = MaterialTheme.colorScheme.primary)
                        }
                    }
                }
            }
        }
    }
}

/** Create or edit a class with its weekly schedule (PRD FR-CLS-01/02). */
@Composable
fun ClassEditScreen(viewModel: ClassEditViewModel, isNew: Boolean, onSaved: (String) -> Unit, onBack: () -> Unit) {
    val form by viewModel.form.collectAsStateWithLifecycle()
    val loading by viewModel.loading.collectAsStateWithLifecycle()
    val saving by viewModel.saving.collectAsStateWithLifecycle()
    val error by viewModel.error.collectAsStateWithLifecycle()
    val localError by viewModel.localError.collectAsStateWithLifecycle()
    val days = stringArrayResource(R.array.day_names)
    val number = KeyboardOptions(keyboardType = KeyboardType.Number)

    ScreenColumn {
        ScreenHeader(title = stringResource(if (isNew) R.string.class_new_title else R.string.class_edit_title), onBack = onBack)
        if (loading) return@ScreenColumn

        GlassCard {
            OutlinedTextField(form.title, { v -> viewModel.update { it.copy(title = v.take(100)) } }, label = { Text(stringResource(R.string.class_title)) }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(form.description, { v -> viewModel.update { it.copy(description = v.take(500)) } }, label = { Text(stringResource(R.string.class_description)) }, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(form.timeZoneId, { v -> viewModel.update { it.copy(timeZoneId = v.take(64)) } }, label = { Text(stringResource(R.string.class_tz)) }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(form.duration, { v -> viewModel.update { it.copy(duration = v.filter(Char::isDigit).take(3)) } }, label = { Text(stringResource(R.string.class_duration)) }, keyboardOptions = number, singleLine = true, modifier = Modifier.fillMaxWidth())
        }

        GlassCard {
            SectionTitle(stringResource(R.string.class_schedule))
            form.slots.forEachIndexed { i, slot ->
                if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                // Day + remove on one line, time + minutes on the next: fits a narrow phone.
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    var open by remember { mutableStateOf(false) }
                    Box(Modifier.weight(1f)) {
                        SecondaryButton(days[slot.dayOfWeek], onClick = { open = true }, icon = R.drawable.ic_event, modifier = Modifier.fillMaxWidth())
                        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                            days.forEachIndexed { d, name ->
                                DropdownMenuItem(text = { Text(name) }, modifier = Modifier.heightIn(min = 48.dp), onClick = {
                                    viewModel.update { f -> f.copy(slots = f.slots.mapIndexed { n, s -> if (n == i) s.copy(dayOfWeek = d) else s }) }
                                    open = false
                                })
                            }
                        }
                    }
                    // Round outlined button, flush with the right edge of the fields below.
                    OutlinedIconButton(
                        onClick = { viewModel.update { f -> f.copy(slots = f.slots.filterIndexed { n, _ -> n != i }) } },
                        modifier = Modifier.size(48.dp),
                        border = BorderStroke(1.5.dp, MaterialTheme.colorScheme.error.copy(alpha = 0.6f)),
                    ) {
                        Icon(painterResource(R.drawable.ic_close), contentDescription = stringResource(R.string.remove), tint = MaterialTheme.colorScheme.error)
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(slot.time, { v -> viewModel.update { f -> f.copy(slots = f.slots.mapIndexed { n, s -> if (n == i) s.copy(time = v.take(5)) else s }) } },
                        label = { Text(stringResource(R.string.class_slot_time)) }, singleLine = true, modifier = Modifier.weight(1f))
                    OutlinedTextField(slot.minutes, { v -> viewModel.update { f -> f.copy(slots = f.slots.mapIndexed { n, s -> if (n == i) s.copy(minutes = v.filter(Char::isDigit).take(3)) else s }) } },
                        label = { Text(stringResource(R.string.class_slot_minutes)) }, keyboardOptions = number, singleLine = true, modifier = Modifier.weight(1f))
                }
            }
            if (form.slots.size < 14) {
                TonalButton(stringResource(R.string.class_add_time), onClick = { viewModel.update { it.copy(slots = it.slots + SlotForm(minutes = it.duration.ifEmpty { "60" })) } },
                    icon = R.drawable.ic_add, modifier = Modifier.fillMaxWidth())
            }
        }

        localError?.let { Text(stringResource(it), color = MaterialTheme.colorScheme.error) }
        error?.let { ErrorMessage(it) }
        PrimaryButton(stringResource(if (saving) R.string.saving else R.string.save), onClick = { viewModel.save(onSaved) }, enabled = !saving,
            icon = R.drawable.ic_check_circle, large = true, modifier = Modifier.fillMaxWidth())
    }
}
