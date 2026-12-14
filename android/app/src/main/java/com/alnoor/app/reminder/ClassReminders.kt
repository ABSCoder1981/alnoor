package com.alnoor.app.reminder

import android.Manifest
import android.app.AlarmManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.alnoor.app.MainActivity
import com.alnoor.app.R
import com.alnoor.app.data.api.ClassSummary
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json

/**
 * Keeps one alarm set for the next class reminder. The weekly times are stored on the phone, so reminders keep coming
 * without opening the app; they are refreshed whenever the home screen loads and removed on sign-out.
 */
object ClassReminders {
    private const val PREFS = "reminders"
    private const val KEY_CLASSES = "classes"
    private const val CHANNEL = "class_reminders"
    private const val EXTRA_TITLES = "titles"
    private const val ACTION_REMIND = "com.alnoor.app.REMIND"
    private val json = Json { ignoreUnknownKeys = true }
    private val serializer = ListSerializer(ReminderClass.serializer())

    fun update(context: Context, classes: List<ClassSummary>) {
        val list = classes.filter { it.isActive && it.schedule.isNotEmpty() }.map { ReminderClass(it.title, it.timeZoneId, it.schedule) }
        prefs(context).edit().putString(KEY_CLASSES, json.encodeToString(serializer, list)).apply()
        schedule(context, System.currentTimeMillis())
    }

    fun clear(context: Context) {
        prefs(context).edit().remove(KEY_CLASSES).apply()
        alarms(context).cancel(alarmIntent(context, emptyList()))
    }

    /** Sets (or removes) the alarm for the first reminder after [afterMillis]. */
    fun schedule(context: Context, afterMillis: Long) {
        val stored = prefs(context).getString(KEY_CLASSES, null)
        val classes = stored?.let { runCatching { json.decodeFromString(serializer, it) }.getOrNull() }.orEmpty()
        val next = ReminderPlan.next(classes, afterMillis)
        val manager = alarms(context)
        if (next == null) {
            manager.cancel(alarmIntent(context, emptyList()))
            return
        }
        val pending = alarmIntent(context, next.titles)
        val exact = Build.VERSION.SDK_INT < Build.VERSION_CODES.S || manager.canScheduleExactAlarms()
        if (exact) {
            manager.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, next.atMillis, pending)
        } else {
            manager.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, next.atMillis, pending) // May be a few minutes late.
        }
    }

    internal fun show(context: Context, intent: Intent) {
        val titles = intent.getStringArrayExtra(EXTRA_TITLES)?.toList().orEmpty()
        val allowed = Build.VERSION.SDK_INT < 33 || ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
        if (titles.isEmpty() || !allowed) return
        val notifications = context.getSystemService(NotificationManager::class.java)
        notifications.createNotificationChannel(
            NotificationChannel(CHANNEL, context.getString(R.string.reminder_channel), NotificationManager.IMPORTANCE_HIGH),
        )
        val open = PendingIntent.getActivity(context, 0, Intent(context, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        notifications.notify(
            CHANNEL.hashCode(),
            NotificationCompat.Builder(context, CHANNEL)
                .setSmallIcon(R.drawable.ic_event)
                .setContentTitle(context.getString(R.string.reminder_title, ReminderPlan.MINUTES_BEFORE.toInt()))
                .setContentText(titles.joinToString(", "))
                .setContentIntent(open)
                .setAutoCancel(true)
                .setPriority(NotificationCompat.PRIORITY_HIGH)
                .build(),
        )
    }

    private fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    private fun alarms(context: Context) = context.getSystemService(AlarmManager::class.java)

    private fun alarmIntent(context: Context, titles: List<String>): PendingIntent = PendingIntent.getBroadcast(
        context,
        0,
        Intent(context, ReminderReceiver::class.java).setAction(ACTION_REMIND).putExtra(EXTRA_TITLES, titles.toTypedArray()),
        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
    )

    internal fun isReminder(intent: Intent) = intent.action == ACTION_REMIND
}

/** Shows the due reminder and sets the next one; also restores the alarm after a restart or an app update. */
class ReminderReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (ClassReminders.isReminder(intent)) {
            ClassReminders.show(context, intent)
            // A minute of slack so an alarm delivered slightly early is not set again for the same class.
            ClassReminders.schedule(context, System.currentTimeMillis() + 60_000)
        } else if (intent.action == Intent.ACTION_BOOT_COMPLETED || intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) {
            ClassReminders.schedule(context, System.currentTimeMillis())
        }
    }
}
