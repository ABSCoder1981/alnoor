package com.alnoor.app.call

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioAttributes
import android.media.RingtoneManager
import android.os.Build
import androidx.annotation.StringRes
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.alnoor.app.ALNoorApplication
import com.alnoor.app.R
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import java.util.UUID

/** Why the phone rings: the class started, or a reminder from the teacher or the class helper (PRD FR-NTF-03). */
enum class CallReason(val wire: String, @param:StringRes val title: Int) {
    Started("started", R.string.call_title),
    Teacher("teacher", R.string.call_title_teacher),
    Helper("helper", R.string.call_title_helper),
    ;

    companion object {
        fun of(value: String?): CallReason = entries.firstOrNull { it.wire == value } ?: Started
    }
}

/** Which class to join, and why the phone rings. */
data class ClassCall(val sessionId: String, val classTitle: String, val reason: CallReason = CallReason.Started) {
    fun putInto(intent: Intent): Intent =
        intent.putExtra(KEY_SESSION, sessionId).putExtra(KEY_TITLE, classTitle).putExtra(KEY_REASON, reason.wire)

    companion object {
        private const val KEY_SESSION = "sessionId"
        private const val KEY_TITLE = "classTitle"
        private const val KEY_REASON = "reason"

        /** From a push message; null for anything that is not a well-formed class call. */
        fun fromMessage(data: Map<String, String>): ClassCall? =
            if (data["type"] == "class_call") create(data[KEY_SESSION], data[KEY_TITLE], data[KEY_REASON]) else null

        fun fromIntent(intent: Intent): ClassCall? =
            create(intent.getStringExtra(KEY_SESSION), intent.getStringExtra(KEY_TITLE), intent.getStringExtra(KEY_REASON))

        private fun create(sessionId: String?, title: String?, reason: String?): ClassCall? {
            val id = sessionId?.let { runCatching { UUID.fromString(it) }.getOrNull() } ?: return null
            return ClassCall(id.toString(), title.orEmpty().take(100), CallReason.of(reason))
        }
    }
}

/**
 * The incoming class call (PRD FR-NTF-02). One notification does all cases: on a locked phone Android opens
 * [IncomingCallActivity] full screen, on a phone in use it shows a pop-up with Join and Cancel. It rings like a phone
 * call and stops by itself. Join only opens the class: the server still checks that the student may enter.
 */
class ClassCalls(private val context: Context, private val scope: CoroutineScope) {
    private val notifications = context.getSystemService(NotificationManager::class.java)
    private var timeout: Job? = null

    private val _ringing = MutableStateFlow<ClassCall?>(null)
    val ringing: StateFlow<ClassCall?> = _ringing.asStateFlow()

    private val _joining = MutableStateFlow<ClassCall?>(null)

    /** Join was tapped; the app opens this class as soon as the student is signed in. */
    val joining: StateFlow<ClassCall?> = _joining.asStateFlow()

    fun ring(call: ClassCall) {
        val allowed = Build.VERSION.SDK_INT < 33 ||
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
        if (!allowed) return
        _ringing.value = call
        createChannel()
        // FLAG_INSISTENT repeats the ringtone until the call is answered, cancelled or times out.
        notifications.notify(NOTIFICATION_ID, notification(call).apply { flags = flags or Notification.FLAG_INSISTENT })
        timeout?.cancel()
        timeout = scope.launch {
            delay(RING_MILLIS)
            stop()
        }
    }

    fun stop() {
        timeout?.cancel()
        _ringing.value = null
        notifications.cancel(NOTIFICATION_ID)
    }

    fun join(call: ClassCall) {
        stop()
        _joining.value = call
    }

    fun joinHandled() {
        _joining.value = null
    }

    /** Signed out: nothing may ring or open for the previous user. */
    fun clear() {
        stop()
        joinHandled()
    }

    private fun createChannel() {
        val channel = NotificationChannel(CHANNEL, context.getString(R.string.call_channel), NotificationManager.IMPORTANCE_HIGH).apply {
            setSound(
                RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE),
                AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_NOTIFICATION_RINGTONE).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build(),
            )
            enableVibration(true)
            vibrationPattern = longArrayOf(0, 800, 600, 800, 600)
            lockscreenVisibility = Notification.VISIBILITY_PUBLIC
        }
        notifications.createNotificationChannel(channel)
    }

    private fun notification(call: ClassCall): Notification {
        val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        fun screen(action: String, code: Int) = PendingIntent.getActivity(context, code, call.putInto(IncomingCallActivity.intent(context, action)), flags)
        val cancel = PendingIntent.getBroadcast(context, 0, Intent(context, CancelCallReceiver::class.java), flags)
        val show = screen(IncomingCallActivity.ACTION_SHOW, 1)
        return NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification_class)
            .setContentTitle(context.getString(call.reason.title))
            .setContentText(call.classTitle)
            .setCategory(NotificationCompat.CATEGORY_CALL)
            .setPriority(NotificationCompat.PRIORITY_MAX)
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setOngoing(true)
            .setTimeoutAfter(RING_MILLIS) // Also stops if the app's process is gone.
            .setContentIntent(show)
            .setFullScreenIntent(show, true)
            .addAction(R.drawable.ic_close, context.getString(R.string.cancel), cancel)
            .addAction(R.drawable.ic_videocam, context.getString(R.string.call_join), screen(IncomingCallActivity.ACTION_JOIN, 2))
            .build()
    }

    private companion object {
        const val CHANNEL = "class_calls"
        const val NOTIFICATION_ID = 1002
        const val RING_MILLIS = 45_000L
    }
}

/** Cancel on the pop-up: stops ringing. The class stays open on the home screen. */
class CancelCallReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        (context.applicationContext as ALNoorApplication).container.calls.stop()
    }
}
