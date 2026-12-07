import { ApiError, NETWORK_ERROR } from './authApi'

/**
 * Clear, user-facing text for login errors (US-01). An account is never locked (PRD 17.3, 2026-12-08): after several
 * wrong passwords in a row the user is asked to wait a short time, with the number of seconds.
 */
export function loginErrorMessage(error: unknown, now: Date = new Date()): string {
  if (!(error instanceof ApiError)) return 'Something went wrong. Please try again.'
  switch (error.code) {
    case 'INVALID_CREDENTIALS':
      return 'The phone number or password is incorrect.'
    case 'WAIT_BEFORE_RETRY': {
      const left = error.retryAt ? Math.ceil((new Date(error.retryAt).getTime() - now.getTime()) / 1000) : 60
      const seconds = Number.isFinite(left) ? Math.min(3600, Math.max(1, left)) : 60
      return `The password was wrong several times. For your safety, please wait ${seconds} second${seconds === 1 ? '' : 's'}, then try again carefully.`
    }
    case 'WEB_TEACHERS_ONLY':
      return 'The web app is for teachers. Students use the ALNoor Android app.'
    case 'ACCOUNT_DEACTIVATED':
      return 'This account has been deactivated.'
    case 'RATE_LIMITED':
      return 'Too many login attempts. Wait a minute and try again.'
    case 'VALIDATION_FAILED':
      return error.fieldErrors.phoneNumber?.[0] ?? 'Check the phone number and password.'
    case NETWORK_ERROR:
      return error.message
    default:
      return 'Something went wrong. Please try again.'
  }
}
