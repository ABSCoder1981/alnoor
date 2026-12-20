import { cleanup, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { MissingStudent, Reminders } from '../api/types'
import { json, renderWithApi } from '../test/renderWithApi'
import { RemindersPanel } from './RemindersPanel'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const student = (over: Partial<MissingStudent>): MissingStudent => ({ id: 'a', name: 'Aisha', state: 'Ready', timesRung: 0, waitSeconds: 0, ...over })
const path = '/api/sessions/s1/reminders'

describe('RemindersPanel', () => {
  it('rings one student and shows the new state and who rang', async () => {
    let sent: unknown
    const after: Reminders = {
      missing: [student({ state: 'Wait', timesRung: 1, waitSeconds: 175 })],
      history: [{ studentName: 'Aisha Khan', rungBy: 'Ammar Ali', rungAt: '2026-12-20T10:00:00Z' }],
    }
    renderWithApi(<RemindersPanel sessionId="s1" />, {
      handlers: {
        [`GET ${path}`]: () => json(200, { missing: [student({})], history: [] }),
        [`POST ${path}`]: (init) => {
          sent = JSON.parse(String(init.body))
          return json(200, { rung: 1, reminders: after })
        },
      },
    })

    await userEvent.click(await screen.findByRole('button', { name: 'Ring Aisha' }))

    expect(await screen.findByText('1 phone is being rung.')).toBeTruthy()
    expect(sent).toEqual({ studentId: 'a' })
    expect(screen.getByText('Rung 1 of 3 times, can ring again in 3 min')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Ring Aisha' }) as HTMLButtonElement).disabled).toBe(true)
    expect(screen.getByText(/Ammar Ali rang Aisha Khan/)).toBeTruthy()
  })

  it('offers no ring for students who may not or cannot be rung', async () => {
    renderWithApi(<RemindersPanel sessionId="s1" />, {
      handlers: { [`GET ${path}`]: () => json(200, { missing: [student({ state: 'NoPhone' }), student({ id: 'b', name: 'Bilal', state: 'LimitReached', timesRung: 3 })], history: [] }) },
    })

    for (const name of ['Ring Aisha', 'Ring Bilal', 'Ring all']) {
      expect(((await screen.findByRole('button', { name })) as HTMLButtonElement).disabled).toBe(true)
    }
    expect(screen.getByText(/Phone cannot be rung/)).toBeTruthy()
    expect(screen.getByText(/Rung 3 times/)).toBeTruthy()
  })

  it('says when everyone is there, and shows a server error', async () => {
    let fail = false
    renderWithApi(<RemindersPanel sessionId="s1" />, {
      handlers: {
        [`GET ${path}`]: () => json(200, { missing: fail ? [] : [student({})], history: [] }),
        [`POST ${path}`]: () => {
          fail = true
          return json(409, { code: 'ALREADY_IN_CLASS', title: 'This student is already in the class.' })
        },
      },
    })

    await userEvent.click(await screen.findByRole('button', { name: 'Ring Aisha' }))
    expect((await screen.findByRole('alert')).textContent).toContain('already in the class')
    expect(await screen.findByText('Everyone is in the class.')).toBeTruthy()
  })
})
