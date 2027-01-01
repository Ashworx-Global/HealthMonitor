package app.healthmonitor.companion.rest

import android.app.AlarmManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.provider.Settings
import androidx.core.app.NotificationCompat
import app.healthmonitor.companion.R

/**
 * Says when a rest is over, also with the screen off or another app in front. Android pauses an app's own timers then,
 * so the end is set as an alarm. With the app in front the phone just vibrates; otherwise it shows a notification.
 */
object RestTimer {
    private const val CHANNEL = "rest"
    private const val NOTIFICATION = 1
    private const val ENDS_AT = "endsAt"
    private val PATTERN = longArrayOf(0, 250, 150, 250)

    @Volatile var appInFront = false
    private var lastFinished = 0L

    fun schedule(context: Context, endsAt: Long) {
        clearNotification(context)
        val alarms = context.getSystemService(AlarmManager::class.java) ?: return
        val intent = alarmIntent(context, endsAt)
        // Android 12 lets people take exact alarms away from an app; a slightly late one is then the best there is.
        if (Build.VERSION.SDK_INT < 31 || alarms.canScheduleExactAlarms()) alarms.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, endsAt, intent)
        else alarms.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, endsAt, intent)
    }

    fun cancel(context: Context) {
        context.getSystemService(AlarmManager::class.java)?.cancel(alarmIntent(context, 0))
        clearNotification(context)
    }

    /** The rest ending at [endsAt] is over. Called by the alarm and by the open app; only the first call for a rest does anything. */
    @Synchronized fun finish(context: Context, endsAt: Long) {
        if (endsAt == lastFinished) return
        lastFinished = endsAt
        if (appInFront || !canNotify(context)) buzz(context) else notify(context)
    }

    fun appOpened(context: Context) { appInFront = true; clearNotification(context) }

    fun canNotify(context: Context): Boolean = context.getSystemService(NotificationManager::class.java)?.areNotificationsEnabled() == true

    fun openNotificationSettings(context: Context) =
        context.startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName))

    private fun alarmIntent(context: Context, endsAt: Long): PendingIntent = PendingIntent.getBroadcast(
        context, 0, Intent(context, RestTimerReceiver::class.java).putExtra(ENDS_AT, endsAt),
        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
    )

    internal fun endsAt(intent: Intent) = intent.getLongExtra(ENDS_AT, 0)

    private fun clearNotification(context: Context) { context.getSystemService(NotificationManager::class.java)?.cancel(NOTIFICATION) }

    private fun notify(context: Context) {
        val manager = context.getSystemService(NotificationManager::class.java) ?: return
        // Vibrates without a sound, like the app itself. People can change that in the phone's notification settings.
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "Rest timer", NotificationManager.IMPORTANCE_HIGH).apply {
            description = "When the rest between two sets is over"
            setSound(null, null); enableVibration(true); vibrationPattern = PATTERN
        })
        val open = context.packageManager.getLaunchIntentForPackage(context.packageName)?.let { PendingIntent.getActivity(context, 0, it, PendingIntent.FLAG_IMMUTABLE) }
        manager.notify(NOTIFICATION, NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_rest_timer)
            .setContentTitle("Rest is over")
            .setContentText("Time for your next set.")
            .setCategory(NotificationCompat.CATEGORY_ALARM)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setContentIntent(open)
            .setAutoCancel(true)
            .build())
    }

    private fun buzz(context: Context) {
        val vibrator = context.getSystemService(Vibrator::class.java) ?: return
        if (vibrator.hasVibrator()) vibrator.vibrate(VibrationEffect.createWaveform(PATTERN, -1))
    }
}

class RestTimerReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) = RestTimer.finish(context.applicationContext, RestTimer.endsAt(intent))
}
