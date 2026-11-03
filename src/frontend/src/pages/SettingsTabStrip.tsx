import { useRef } from 'react'
import clsx from 'clsx'
import { tabDomId } from './settingsScopes'

export interface SettingsTabOption {
  id: string
  label: string
}

/** The page's own tab strip, standing in until the design system has one. */
export function SettingsTabStrip({
  tabs,
  selected,
  onChoose,
}: {
  tabs: SettingsTabOption[]
  selected: string
  onChoose: (id: string) => void
}) {
  const buttons = useRef<Array<HTMLButtonElement | null>>([])
  const found = tabs.findIndex((tab) => tab.id === selected)
  const at = found < 0 ? 0 : found

  const chooseAt = (index: number) => {
    const wrapped = (index + tabs.length) % tabs.length
    const tab = tabs[wrapped]
    if (tab === undefined) return

    onChoose(tab.id)
    buttons.current[wrapped]?.focus()
  }

  const onKeyDown = (event: React.KeyboardEvent<HTMLButtonElement>) => {
    switch (event.key) {
      case 'ArrowRight':
        chooseAt(at + 1)
        break
      case 'ArrowLeft':
        chooseAt(at - 1)
        break
      case 'Home':
        chooseAt(0)
        break
      case 'End':
        chooseAt(tabs.length - 1)
        break
      default:
        return
    }

    event.preventDefault()
  }

  return (
    <div
      role="tablist"
      aria-label="Settings"
      className="mb-6 flex gap-2 overflow-x-auto pb-1"
    >
      {tabs.map((tab, index) => (
        <button
          key={tab.id}
          ref={(node) => {
            buttons.current[index] = node
          }}
          type="button"
          role="tab"
          id={tabDomId(tab.id)}
          aria-selected={index === at}
          aria-controls={index === at ? 'settings-panel' : undefined}
          tabIndex={index === at ? 0 : -1}
          title={tab.label}
          onClick={() => onChoose(tab.id)}
          onKeyDown={onKeyDown}
          className={clsx(
            'max-w-full shrink-0 truncate rounded-sm border px-3 py-1.5 text-sm transition-colors',
            'focus-visible:border-primary focus-visible:outline-none',
            index === at
              ? 'border-rule bg-raised font-medium text-ink-1'
              : 'border-transparent text-ink-2 hover:bg-sunken',
          )}
        >
          {tab.label}
        </button>
      ))}
    </div>
  )
}
