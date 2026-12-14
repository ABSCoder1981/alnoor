package com.alnoor.app.ui.students

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri

/**
 * "Send on WhatsApp" for a new or reset sign-in (owner request 2026-12-14). Opens WhatsApp on the student's number
 * with the message filled in; the teacher presses Send there. Same message as the web app (web/src/students).
 */
object WhatsApp {
    fun signInMessage(name: String, phone: String, password: String, appUrl: String): String = listOf(
        "Assalamu alaikum $name,",
        "here is your sign-in for the ALNoor Quran class.",
        "Phone: $phone",
        "Password: $password",
        "App: $appUrl",
        "You can change the password in the app.",
    ).joinToString("\n")

    fun digits(phone: String): String = phone.filter { it.isDigit() }

    /** WhatsApp directly (nothing passes through a web page); without WhatsApp, the phone's share sheet. */
    fun send(context: Context, phone: String, message: String) {
        val direct = Intent(Intent.ACTION_VIEW, Uri.parse("whatsapp://send?phone=${digits(phone)}&text=${Uri.encode(message)}"))
        try {
            context.startActivity(direct)
        } catch (_: ActivityNotFoundException) {
            val share = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, message)
            context.startActivity(Intent.createChooser(share, null))
        }
    }
}
