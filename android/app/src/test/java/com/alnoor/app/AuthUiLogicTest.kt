package com.alnoor.app

import com.alnoor.app.data.auth.ApiException
import com.alnoor.app.ui.auth.AuthViewModel
import com.alnoor.app.ui.auth.PhoneInput
import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.Instant

class AuthUiLogicTest {
    @Test
    fun phoneNumbersAreJoinedWithTheCountryCode() {
        assertEquals("+919876543210", PhoneInput.toInternational("+91", "98765 43210"))
        assertEquals("+919876543210", PhoneInput.toInternational("+91", "098765-43210"))
        assertEquals("+447911123456", PhoneInput.toInternational("+44", "(07911) 123456"))
        assertEquals("", PhoneInput.toInternational("+91", "  "))
    }

    @Test
    fun repeatedWrongPasswordsAskToWaitWithTheSecondsLeftNeverALock() {
        val error = ApiException(429, "WAIT_BEFORE_RETRY", "Wait", retryAt = "2026-11-25T10:00:45Z")

        val text = AuthViewModel.loginError(error, now = Instant.parse("2026-11-25T10:00:00Z"))

        assertEquals(R.plurals.auth_error_wait_seconds_plural, text.id)
        assertEquals(listOf<Any>(45L), text.args)
        assertEquals(45, text.quantity)

        // Without a time from the server: a minute; never zero or negative.
        assertEquals(listOf<Any>(60L), AuthViewModel.loginError(ApiException(429, "WAIT_BEFORE_RETRY", "Wait")).args)
        val late = ApiException(429, "WAIT_BEFORE_RETRY", "Wait", retryAt = "2026-11-25T09:59:00Z")
        assertEquals(listOf<Any>(1L), AuthViewModel.loginError(late, now = Instant.parse("2026-11-25T10:00:00Z")).args)
    }

    @Test
    fun wrongPasswordAndUnknownPhoneShareOneMessage() {
        assertEquals(R.string.auth_error_invalid_credentials, AuthViewModel.loginError(ApiException(401, "INVALID_CREDENTIALS", "x")).id)
    }

    @Test
    fun unexpectedErrorsNeverShowServerDetails() {
        assertEquals(R.string.auth_error_generic, AuthViewModel.loginError(ApiException(500, "INTERNAL_ERROR", "stack trace")).id)
        assertEquals(R.string.auth_error_network, AuthViewModel.loginError(ApiException(0, ApiException.NETWORK_ERROR, "x")).id)
    }
}
