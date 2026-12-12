import { describe, expect, it } from 'vitest'
import { sentenceOf } from './chats'
import { ApiError } from './http'

describe('sentenceOf', () => {
  it('RefusalWithItsSentence_IsTheSentence', () => {
    expect(sentenceOf(new ApiError('This chat is still writing its last reply.', 409, true))).toBe(
      'This chat is still writing its last reply.',
    )
    expect(sentenceOf(new ApiError('The chat could not be saved on this computer.', 500, true))).toBe(
      'The chat could not be saved on this computer.',
    )
  })

  it('FailureWithNoSentence_IsThePlainCause', () => {
    expect(sentenceOf(new ApiError('404 Not Found', 404, false))).toBe(
      "The app's server turned the request down.",
    )
    expect(sentenceOf(new ApiError('', null, false))).toBe("The app's server didn't answer.")
    expect(sentenceOf(new Error('socket hang up'))).toBe('The change could not be sent.')

    const sentence = sentenceOf(new ApiError('500 Internal Server Error', 500, false))
    expect(sentence).not.toContain('500')
    expect(sentence).not.toContain('Internal Server Error')
  })
})
