import { describe, expect, it } from 'vitest'
import { ApiError } from './authApi'
import { loginErrorMessage } from './messages'
import { toInternational } from './phone'

describe('toInternational', () => {
  it.each([
    ['+91', '98765 43210', '+919876543210'],
    ['+91', '098765-43210', '+919876543210'],
    ['+44', '(07911) 123456', '+447911123456'],
    ['+91', '   ', ''],
  ])('%s + %s -> %s', (code, number, expected) => {
    expect(toInternational(code, number)).toBe(expected)
  })
})

describe('loginErrorMessage', () => {
  it('asks to wait the seconds left after repeated wrong passwords (never a lock)', () => {
    const now = new Date('2026-11-25T10:00:00Z')
    const error = new ApiError(429, 'WAIT_BEFORE_RETRY', 'Wait', {}, '2026-11-25T10:00:45Z')

    expect(loginErrorMessage(error, now)).toBe(
      'The password was wrong several times. For your safety, please wait 45 seconds, then try again carefully.',
    )
    expect(loginErrorMessage(new ApiError(429, 'WAIT_BEFORE_RETRY', 'Wait'), now)).toMatch(/wait 60 seconds/)
    expect(loginErrorMessage(new ApiError(429, 'WAIT_BEFORE_RETRY', 'Wait', {}, '2026-11-25T09:59:00Z'), now)).toMatch(/wait 1 second,/)
  })

  it('tells a student that the web app is for teachers', () => {
    expect(loginErrorMessage(new ApiError(403, 'WEB_TEACHERS_ONLY', 'x'))).toBe('The web app is for teachers. Students use the ALNoor Android app.')
  })

  it('uses one message for wrong password and unknown phone', () => {
    expect(loginErrorMessage(new ApiError(401, 'INVALID_CREDENTIALS', 'x'))).toBe('The phone number or password is incorrect.')
  })

  it('shows the phone validation message from the server', () => {
    const error = new ApiError(400, 'VALIDATION_FAILED', 'x', { phoneNumber: ['Enter the phone number with its country code.'] })

    expect(loginErrorMessage(error)).toBe('Enter the phone number with its country code.')
  })

  it('never shows internal details for unexpected errors', () => {
    expect(loginErrorMessage(new ApiError(500, 'INTERNAL_ERROR', 'NullReferenceException at ...'))).toBe('Something went wrong. Please try again.')
    expect(loginErrorMessage(new Error('boom'))).toBe('Something went wrong. Please try again.')
  })
})
