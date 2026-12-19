package com.alnoor.app.call

import android.content.Context
import android.util.Log
import com.alnoor.app.ALNoorApplication
import com.alnoor.app.BuildConfig
import com.alnoor.app.data.api.AlNoorApi
import com.alnoor.app.data.api.PushDeviceRequest
import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.data.auth.AuthRepository
import com.google.firebase.FirebaseApp
import com.google.firebase.FirebaseOptions
import com.google.firebase.messaging.FirebaseMessaging
import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking

private const val TAG = "ALNoorPush"

/**
 * Tells the server where this phone can be called (PRD FR-NTF-02). Off when the app was built without
 * google-services.json, and harmless on phones without Google Play services: the home screen still shows live classes.
 */
class PushRegistration(context: Context, private val auth: AuthRepository, private val api: AlNoorApi, private val scope: CoroutineScope) {
    private val enabled = BuildConfig.FIREBASE_APP_ID.isNotEmpty()

    init {
        if (enabled) {
            FirebaseApp.initializeApp(
                context,
                FirebaseOptions.Builder()
                    .setApplicationId(BuildConfig.FIREBASE_APP_ID)
                    .setApiKey(BuildConfig.FIREBASE_API_KEY)
                    .setProjectId(BuildConfig.FIREBASE_PROJECT_ID)
                    .setGcmSenderId(BuildConfig.FIREBASE_SENDER_ID)
                    .build(),
            )
        }
    }

    /** A student signed in or opened the app. Repeated each time, so a failed attempt is made good at the next start. */
    fun register() {
        if (!enabled) return
        FirebaseMessaging.getInstance().token.addOnCompleteListener { task ->
            if (task.isSuccessful) send(task.result) else Log.w(TAG, "No push token: ${task.exception?.javaClass?.simpleName}")
        }
    }

    /** Google replaced the token, possibly while the app is closed. */
    fun tokenChanged(token: String) {
        scope.launch {
            if (auth.hasStoredSession() && auth.refreshAfter(null) != null) send(token)
        }
    }

    private fun send(token: String) {
        scope.launch {
            try {
                api.call { registerPushDevice(PushDeviceRequest(token)) }
            } catch (e: ApiException) {
                Log.w(TAG, "This phone could not be registered for class calls: ${e.code}")
            }
        }
    }
}

/** Receives class calls, also when the app is closed. */
class PushMessagingService : FirebaseMessagingService() {
    private val container get() = (application as ALNoorApplication).container

    override fun onMessageReceived(message: RemoteMessage) {
        val call = ClassCall.fromMessage(message.data) ?: return
        // Already in a class, or signed out on this phone while the server could not be told. (Runs on a worker thread.)
        if (container.classroom.isActive || !runBlocking { container.auth.hasStoredSession() }) return
        container.calls.ring(call)
    }

    override fun onNewToken(token: String) = container.push.tokenChanged(token)
}
