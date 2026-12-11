import { describe, expect, it } from 'vitest'
import type { Comment } from '../api/types'
import { handRaisedAt, mergeComments, parseComment } from './comments'

const c = (id: string, sentAt: string, text = id): Comment => ({ id, userId: 'u', name: 'Aisha', role: 'Student', text, sentAt })

describe('comments', () => {
  it('merges without duplicates, oldest first', () => {
    const merged = mergeComments([c('b', '2026-12-11T10:00:02Z')], [c('a', '2026-12-11T10:00:01Z'), c('b', '2026-12-11T10:00:02Z')])
    expect(merged.map((x) => x.id)).toEqual(['a', 'b'])
  })

  it('keeps the newest 100', () => {
    const many = Array.from({ length: 120 }, (_, i) => c(`m${i}`, `2026-12-11T10:${String(Math.floor(i / 60)).padStart(2, '0')}:${String(i % 60).padStart(2, '0')}Z`))
    const merged = mergeComments([], many)
    expect(merged).toHaveLength(100)
    expect(merged[0].id).toBe('m20')
  })

  it('parses only well-formed comments', () => {
    expect(parseComment(JSON.stringify(c('x', '2026-12-11T10:00:00Z')))?.id).toBe('x')
    expect(parseComment('{"type":"muted"}')).toBeNull()
    expect(parseComment(JSON.stringify({ ...c('y', 'z'), role: 'Admin' }))).toBeNull()
    expect(parseComment('not json')).toBeNull()
  })

  it('reads the raised-hand attribute', () => {
    expect(handRaisedAt({ hand: '1765440000000' })).toBe(1765440000000)
    expect(handRaisedAt({ hand: '' })).toBeNull()
    expect(handRaisedAt({ role: 'student' })).toBeNull()
    expect(handRaisedAt(undefined)).toBeNull()
    expect(handRaisedAt({ hand: 'yes' })).toBeNull()
  })
})
