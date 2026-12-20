package com.alnoor.app.call

import android.app.KeyguardManager
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.lifecycleScope
import com.alnoor.app.ALNoorApplication
import com.alnoor.app.MainActivity
import com.alnoor.app.R
import com.alnoor.app.ui.common.BrandMark
import com.alnoor.app.ui.common.GlassBackground
import com.alnoor.app.ui.common.PrimaryButton
import com.alnoor.app.ui.common.SecondaryButton
import com.alnoor.app.ui.theme.ALNoorTheme
import kotlinx.coroutines.launch

/**
 * The full-screen call, shown over the lock screen: only the class title, Join (the teacher: Start
 * class) and Cancel. Not exported, so no other app can make someone join or start a class.
 */
class IncomingCallActivity : ComponentActivity() {
    private val calls get() = (application as ALNoorApplication).container.calls
    private var answered = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        showOverLockScreen()
        enableEdgeToEdge()
        handle(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handle(intent)
    }

    private fun handle(intent: Intent) {
        val call = ClassCall.fromIntent(intent) ?: return finish()
        answered = false // This screen may be reused for a newer call.
        if (intent.action == ACTION_JOIN) return join(call)

        setContent {
            ALNoorTheme { CallScreen(call, onJoin = { join(call) }, onCancel = { calls.stop() }) }
        }
        // Cancelled (here or on the pop-up) or timed out.
        lifecycleScope.launch { calls.ringing.collect { if (it == null && !answered) finish() } }
    }

    private fun join(call: ClassCall) {
        if (answered) return
        answered = true
        calls.stop()
        val keyguard = getSystemService(KeyguardManager::class.java)
        if (!keyguard.isKeyguardLocked) return openClass(call)
        // The class itself is never shown over the lock screen: the phone asks for its PIN or pattern first.
        keyguard.requestDismissKeyguard(
            this,
            object : KeyguardManager.KeyguardDismissCallback() {
                override fun onDismissSucceeded() = openClass(call)
                override fun onDismissCancelled() = finish()
                override fun onDismissError() = finish()
            },
        )
    }

    private fun openClass(call: ClassCall) {
        calls.join(call)
        startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP))
        finish()
    }

    @Suppress("DEPRECATION")
    private fun showOverLockScreen() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            setShowWhenLocked(true)
            setTurnScreenOn(true)
        } else {
            window.addFlags(WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED or WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON)
        }
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    companion object {
        const val ACTION_SHOW = "com.alnoor.app.call.SHOW"
        const val ACTION_JOIN = "com.alnoor.app.call.JOIN"

        fun intent(context: Context, action: String): Intent =
            Intent(context, IncomingCallActivity::class.java).setAction(action).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}

@Composable
private fun CallScreen(call: ClassCall, onJoin: () -> Unit, onCancel: () -> Unit) {
    GlassBackground {
        Column(
            Modifier.fillMaxSize().safeDrawingPadding().verticalScroll(rememberScrollState()).padding(24.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            BrandMark(size = 160.dp)
            Text(stringResource(call.reason.title), style = MaterialTheme.typography.titleLarge, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.onBackground)
            Text(call.classTitle, style = MaterialTheme.typography.headlineMedium, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.primary)
            PrimaryButton(stringResource(call.reason.answer), onClick = onJoin, icon = R.drawable.ic_videocam, large = true, modifier = Modifier.fillMaxWidth())
            SecondaryButton(stringResource(R.string.cancel), onClick = onCancel, icon = R.drawable.ic_close, danger = true, modifier = Modifier.fillMaxWidth())
        }
    }
}
