import type { JudgeSession } from '../api/runs'

/** Which end of the list the card reads from. */
export type JudgeSessionOrder = 'newest' | 'oldest'

/** The sessions by when they started, in `order`; a new array, stable so equal starts keep the API's number order. */
export const orderJudgeSessions = (
  sessions: JudgeSession[],
  order: JudgeSessionOrder,
): JudgeSession[] =>
  sessions
    .map((session, index) => ({ session, index, at: Date.parse(session.startedAt) }))
    .sort((a, b) => (order === 'newest' ? b.at - a.at : a.at - b.at) || a.index - b.index)
    .map((entry) => entry.session)
