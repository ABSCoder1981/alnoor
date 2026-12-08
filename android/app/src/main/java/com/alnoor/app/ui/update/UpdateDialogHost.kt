package com.alnoor.app.ui.update

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.alnoor.app.R
import com.alnoor.app.livekit.ClassroomManager
import com.alnoor.app.livekit.ClassroomStatus
import com.alnoor.app.update.AppUpdater
import com.alnoor.app.update.UpdateFailure
import com.alnoor.app.update.UpdateLogic
import com.alnoor.app.update.UpdateState

private val LiveClassStatuses = setOf(ClassroomStatus.Joining, ClassroomStatus.Connected, ClassroomStatus.Reconnecting, ClassroomStatus.Rejoining)

/**
 * The "Please update" pop-up (PRD FR-APP-01). Checks for a new version whenever the app comes to the front and shows
 * the update steps in one dialog. Never shown during a live class: it appears after the class.
 */
@Composable
fun UpdateDialogHost(updater: AppUpdater, classroom: ClassroomManager) {
    val state by updater.state.collectAsStateWithLifecycle()
    val classroomState by classroom.state.collectAsStateWithLifecycle()

    val owner = LocalLifecycleOwner.current
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event -> if (event == Lifecycle.Event.ON_START) updater.onAppStarted() }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }

    val active = state as? UpdateState.Active ?: return
    if (classroomState.status in LiveClassStatuses) return

    val context = LocalContext.current
    val release = active.release
    val megabytes = UpdateLogic.megabytes(release.sizeBytes)
    val big = Modifier.heightIn(min = 48.dp)
    // Back or tapping outside closes the question only when the update may be postponed and nothing is in progress.
    val canPostpone = !active.required && (active is UpdateState.Available || active is UpdateState.NeedsInstallPermission || active is UpdateState.Failed)

    AlertDialog(
        onDismissRequest = { if (canPostpone) updater.postpone() },
        properties = DialogProperties(dismissOnBackPress = canPostpone, dismissOnClickOutside = false),
        title = {
            Text(
                stringResource(
                    when (active) {
                        is UpdateState.Available -> R.string.update_available_title
                        is UpdateState.NeedsInstallPermission -> R.string.update_permission_title
                        is UpdateState.Downloading -> R.string.update_downloading_title
                        is UpdateState.Installing -> R.string.update_installing_title
                        is UpdateState.Failed -> R.string.update_failed_title
                    },
                ),
            )
        },
        text = {
            Column {
                when (active) {
                    is UpdateState.Available -> {
                        Text(stringResource(if (active.required) R.string.update_required_body else R.string.update_available_body, release.versionName))
                        Text(stringResource(R.string.update_size, megabytes), modifier = Modifier.padding(top = 8.dp))
                        release.releaseNotes?.takeIf { it.isNotBlank() }?.let {
                            Text(stringResource(R.string.update_whats_new), modifier = Modifier.padding(top = 12.dp))
                            Text(it)
                        }
                    }
                    is UpdateState.NeedsInstallPermission -> Text(stringResource(R.string.update_permission_body))
                    is UpdateState.Downloading -> {
                        val percent = UpdateLogic.percent(active.bytes, release.sizeBytes)
                        Text(stringResource(R.string.update_downloading_body, percent, megabytes))
                        LinearProgressIndicator(progress = { percent / 100f }, modifier = Modifier.fillMaxWidth().padding(top = 12.dp))
                    }
                    is UpdateState.Installing -> Text(stringResource(R.string.update_installing_body))
                    is UpdateState.Failed -> Text(
                        stringResource(
                            when (active.reason) {
                                UpdateFailure.Network -> R.string.update_failed_network
                                UpdateFailure.Corrupt -> R.string.update_failed_corrupt
                                UpdateFailure.NoSpace -> R.string.update_failed_space
                                UpdateFailure.InstallBlocked -> R.string.update_failed_blocked
                                UpdateFailure.Install -> R.string.update_failed_install
                            },
                        ),
                    )
                }
            }
        },
        confirmButton = {
            when (active) {
                is UpdateState.Available -> Button(onClick = updater::startUpdate, modifier = big) { Text(stringResource(R.string.update_now)) }
                is UpdateState.NeedsInstallPermission -> Button(onClick = { openInstallSettings(context) }, modifier = big) { Text(stringResource(R.string.update_open_settings)) }
                is UpdateState.Failed -> Button(onClick = updater::startUpdate, modifier = big) { Text(stringResource(R.string.update_try_again)) }
                is UpdateState.Downloading, is UpdateState.Installing -> TextButton(onClick = updater::cancel, modifier = big) { Text(stringResource(R.string.update_cancel)) }
            }
        },
        dismissButton = {
            if (canPostpone) TextButton(onClick = updater::postpone, modifier = big) { Text(stringResource(R.string.update_later)) }
        },
    )
}

/** Android's "Install unknown apps" screen for this app, where the user switches the permission on once. */
private fun openInstallSettings(context: Context) {
    val forThisApp = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
    try {
        context.startActivity(forThisApp)
    } catch (_: ActivityNotFoundException) {
        context.startActivity(Intent(Settings.ACTION_SECURITY_SETTINGS))
    }
}
