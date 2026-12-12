import { useState } from 'react'
import { PillButton, Spinner } from '../../ds/components'
import { keyAction } from './chatDraft'

/** The words being written now, and the one button that sends them. */
export function ChatComposer({
  value,
  onChange,
  onSend,
  sending,
  writing,
  cannotSend,
  announcement,
}: {
  value: string
  onChange: (words: string) => void
  onSend: (words: string) => void
  sending: boolean
  writing: boolean
  cannotSend: boolean
  announcement: string | null
}) {
  const [focused, setFocused] = useState(false)
  const sendDisabled = value.trim() === '' || sending || writing || cannotSend

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <textarea
        aria-label="Message"
        rows={3}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onFocus={() => setFocused(true)}
        onBlur={() => setFocused(false)}
        onKeyDown={(event) => {
          const action = keyAction({
            key: event.key,
            shiftKey: event.shiftKey,
            isComposing: event.nativeEvent.isComposing,
          })

          if (action !== 'send') return

          event.preventDefault()
          if (sendDisabled) return

          onSend(value)
        }}
        style={{
          boxSizing: 'border-box',
          width: '100%',
          resize: 'vertical',
          padding: '9px 11px',
          fontFamily: 'var(--font-ui)',
          fontSize: 13.5,
          lineHeight: 1.5,
          color: 'var(--text-1)',
          background: 'var(--surface-raised)',
          border: '1px solid ' + (focused ? 'var(--accent-primary)' : 'var(--border-hair)'),
          borderRadius: 'var(--radius-md)',
          outline: 'none',
        }}
      />

      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
        <PillButton tone="primary" disabled={sendDisabled} onClick={() => onSend(value)}>
          {sending && <Spinner size={12} />}
          send
        </PillButton>
      </div>

      <div role="status" className="sr-only">
        {announcement}
      </div>
    </div>
  )
}
