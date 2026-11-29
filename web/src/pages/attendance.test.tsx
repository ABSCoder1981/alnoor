import { cleanup, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { SessionAttendance, Usage } from '../api/types'
import { formatDuration } from '../format'
import { json, renderWithApi } from '../test/renderWithApi'
import { SessionAttendancePage, StudentAttendancePage, UsageCard } from './AttendancePages'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const attendance: SessionAttendance = {
  session: { id: 's1', classId: 'c1', classTitle: 'Tajweed A', status: 'Ended', startedAt: '2026-11-29T11:30:00Z', endedAt: '2026-11-29T12:30:00Z', endReason: 'Timeout' },
  records: [
    { studentId: 'u1', fullName: 'Aisha Khan', status: 'Present', firstJoinedAt: '2026-11-29T11:31:00Z', lastLeftAt: '2026-11-29T12:30:00Z', durationSeconds: 3480, connectionCount: 3, isConnected: false },
    { studentId: 'u2', fullName: 'Bilal Shaikh', status: 'Absent', firstJoinedAt: null, lastLeftAt: null, durationSeconds: 0, connectionCount: 0, isConnected: false },
  ],
}

describe('SessionAttendancePage', () => {
  it('lists present and absent students with time, reconnects and the end reason', async () => {
    renderWithApi(<SessionAttendancePage />, {
      path: '/sessions/s1/attendance',
      route: '/sessions/:sessionId/attendance',
      handlers: { 'GET /api/sessions/s1/attendance': () => json(200, attendance) },
    })

    expect(await screen.findByRole('heading', { name: 'Attendance – Tajweed A' })).toBeTruthy()
    expect(screen.getByText(/1 present, 1 absent/)).toBeTruthy()
    expect(screen.getByText(/Ended automatically/)).toBeTruthy()
    const aisha = screen.getByRole('link', { name: 'Aisha Khan' }).closest('tr')!
    expect(within(aisha).getByText('58 min')).toBeTruthy()
    expect(within(aisha).getByText('2')).toBeTruthy() // 3 connections = 2 reconnects.
    const bilal = screen.getByRole('link', { name: 'Bilal Shaikh' }).closest('tr')!
    expect(within(bilal).getByText('Absent')).toBeTruthy()
  })

  it('shows an error with retry when it cannot load', async () => {
    renderWithApi(<SessionAttendancePage />, {
      path: '/sessions/s1/attendance',
      route: '/sessions/:sessionId/attendance',
      handlers: { 'GET /api/sessions/s1/attendance': () => json(404, { code: 'NOT_FOUND', title: 'Not found.' }) },
    })

    expect(await screen.findByRole('button', { name: 'Try again' })).toBeTruthy()
  })
})

describe('StudentAttendancePage', () => {
  it('shows the history and an empty state', async () => {
    renderWithApi(<StudentAttendancePage />, {
      path: '/students/u1/attendance',
      route: '/students/:studentId/attendance',
      handlers: {
        'GET /api/students/u1/attendance': () =>
          json(200, {
            items: [{ sessionId: 's1', classId: 'c1', classTitle: 'Tajweed A', startedAt: '2026-11-29T11:30:00Z', endedAt: '2026-11-29T12:30:00Z', status: 'Present', durationSeconds: 3000 }],
            page: 1,
            pageSize: 20,
            totalCount: 1,
          }),
      },
    })
    expect(await screen.findByText('Tajweed A')).toBeTruthy()
    expect(screen.getByText('50 min')).toBeTruthy()
    cleanup()

    renderWithApi(<StudentAttendancePage />, {
      path: '/students/u2/attendance',
      route: '/students/:studentId/attendance',
      handlers: { 'GET /api/students/u2/attendance': () => json(200, { items: [], page: 1, pageSize: 20, totalCount: 0 }) },
    })
    expect(await screen.findByText(/No finished classes/)).toBeTruthy()
  })
})

describe('UsageCard', () => {
  const usage = (percent: number): Usage => ({ month: '2026-11-01', usedMinutes: percent * 50, allowanceMinutes: 5000, percent, alertPercent: percent >= 95 ? 95 : percent >= 80 ? 80 : percent >= 60 ? 60 : null })

  it('asks for a decision from 80%', async () => {
    renderWithApi(<UsageCard />, { handlers: { 'GET /api/usage/current': () => json(200, usage(82)) } })
    expect(await screen.findByText(/4,100 of 5,000 participant-minutes used \(82%\)/)).toBeTruthy()
    expect(screen.getByRole('alert').textContent).toContain('Decision needed')
  })

  it('stays quiet when usage is low, and hides itself on errors', async () => {
    renderWithApi(<UsageCard />, { handlers: { 'GET /api/usage/current': () => json(200, usage(20)) } })
    expect(await screen.findByText(/\(20%\)/)).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    cleanup()

    renderWithApi(<UsageCard />, { handlers: {} })
    await new Promise((r) => setTimeout(r, 50))
    expect(screen.queryByText(/participant-minutes/)).toBeNull()
  })
})

describe('formatDuration', () => {
  it('formats seconds, minutes and hours', () => {
    expect([formatDuration(45), formatDuration(60), formatDuration(3480), formatDuration(3600), formatDuration(3900)]).toEqual(['45 s', '1 min', '58 min', '1 h', '1 h 5 min'])
  })
})
