import type { Comment } from '../api/types'

/** Room data topic the server uses for new comments (see backend LiveKitRoomService.CommentTopic). */
export const COMMENT_TOPIC = 'alnoor.comments'

/** Participant attribute the server sets while a student's hand is raised (value: when, in ms). */
export const HAND_ATTRIBUTE = 'hand'

export const MAX_COMMENT_LENGTH = 300
const MAX_KEPT = 100

/** Adds comments without duplicates (a comment can arrive from the room and from a reload), oldest first. */
export function mergeComments(current: Comment[], incoming: Comment[]): Comment[] {
  const byId = new Map(current.map((c) => [c.id, c]))
  for (const c of incoming) byId.set(c.id, c)
  return [...byId.values()].sort((a, b) => a.sentAt.localeCompare(b.sentAt)).slice(-MAX_KEPT)
}

/** Reads a comment sent through the room; anything that does not look like one is ignored. */
export function parseComment(text: string): Comment | null {
  try {
    const c = JSON.parse(text) as Partial<Comment>
    const ok =
      typeof c.id === 'string' &&
      typeof c.userId === 'string' &&
      typeof c.name === 'string' &&
      (c.role === 'Teacher' || c.role === 'Student') &&
      typeof c.text === 'string' &&
      typeof c.sentAt === 'string'
    return ok ? (c as Comment) : null
  } catch {
    return null // Not JSON: not a comment.
  }
}

/** Participant attribute on the one student the teacher shows large for everyone. */
export const SPOTLIGHT_ATTRIBUTE = 'spotlight'

/** The identity of the highlighted participant, or null. */
export function spotlightedId(participants: ReadonlyArray<{ identity: string; attributes?: Readonly<Record<string, string>> }>): string | null {
  return participants.find((p) => p.attributes?.[SPOTLIGHT_ATTRIBUTE] === '1')?.identity ?? null
}

/** When a hand was raised (ms), or null when it is down. */
export function handRaisedAt(attributes: Readonly<Record<string, string>> | undefined): number | null {
  const value = attributes?.[HAND_ATTRIBUTE]
  if (!value) return null
  const at = Number(value)
  return Number.isFinite(at) && at > 0 ? at : null
}
