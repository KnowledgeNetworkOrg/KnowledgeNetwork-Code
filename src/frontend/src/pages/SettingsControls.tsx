import { useId } from 'react'
import clsx from 'clsx'
import { Select, type SelectOption } from '../ds/components'
import type { IgnoredValue, OldBoardEntry } from '../api/settings'

export const SECONDARY_BUTTON =
  'flex items-center gap-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken disabled:cursor-not-allowed disabled:text-ink-3'

export function Section({
  title,
  blurb,
  children,
}: {
  title: string
  blurb: string
  children: React.ReactNode
}) {
  return (
    <section className="mb-6 rounded-xl border border-rule bg-paper p-5">
      <h3 className="font-medium text-ink-1">{title}</h3>
      <p className="mt-1 mb-4 text-sm leading-relaxed text-ink-2">{blurb}</p>
      <div className="flex flex-col gap-4">{children}</div>
    </section>
  )
}

export function IgnoredValues({ values }: { values: IgnoredValue[] }) {
  if (values.length === 0) return null

  return (
    <Section
      title="Ignored values"
      blurb="These sit in a file that has no effect on them. Nothing is deleted; they are only reported."
    >
      <ul className="flex flex-col gap-3">
        {values.map((ignored, at) => (
          <li key={at} className="text-sm">
            <span className="font-mono text-ink-1">{ignored.key}</span> in{' '}
            <span className="font-mono break-all text-ink-2">{ignored.file}</span>
            <span className="mt-0.5 block text-xs text-ink-3">{ignored.why}</span>
          </li>
        ))}
      </ul>
    </Section>
  )
}

export function OldBoards({ entries }: { entries: OldBoardEntry[] }) {
  if (entries.length === 0) return null

  return (
    <Section
      title="Boards from your old settings file"
      blurb="Each board from the one settings file, ready to commit into a project. This panel goes once a project's shared file names the same board."
    >
      <div className="flex flex-col gap-4">
        {entries.map((old, at) => (
          <div key={at} className="rounded-lg border border-rule bg-raised p-3">
            <h4 className="text-sm font-medium text-ink-1">{old.board}</h4>
            <pre className="mt-2 overflow-x-auto rounded bg-sunken p-3 text-xs text-ink-1">
              {old.settingsText}
            </pre>
            {old.projectPath !== null ? (
              <p className="mt-2 text-xs text-ink-2">
                Commit this file in{' '}
                <span className="font-mono break-all">{old.projectPath}</span>.
              </p>
            ) : (
              <p className="mt-2 text-xs text-ink-2">{old.advice}</p>
            )}
          </div>
        ))}
      </div>
    </Section>
  )
}

export function StorageNote({ children }: { children: React.ReactNode }) {
  return (
    <p className="mt-6 border-t border-hair pt-4 text-xs leading-relaxed text-ink-3">
      {children}
    </p>
  )
}

// A labelled selector laid out as `Field` is: `Field` takes text only.
export function SelectField({
  label,
  hint,
  ariaLabel,
  value,
  options,
  disabled,
  onChange,
}: {
  label: string
  hint?: string
  ariaLabel: string
  value: string
  options: SelectOption[]
  disabled?: boolean
  onChange: (value: string) => void
}) {
  const hintId = useId()

  return (
    <label className="block">
      <span className="text-sm font-medium text-ink-1">{label}</span>
      <Select
        size="md"
        ariaLabel={ariaLabel}
        describedBy={hint === undefined ? undefined : hintId}
        value={value}
        disabled={disabled}
        onChange={onChange}
        options={options}
        style={{ marginTop: 6 }}
      />
      {hint !== undefined && (
        <span id={hintId} className="mt-1 block text-xs text-ink-3">
          {hint}
        </span>
      )}
    </label>
  )
}

export function Field({
  label,
  hint,
  value,
  inputMode,
  onChange,
}: {
  label: string
  hint: string
  value: string
  inputMode?: 'numeric'
  onChange: (value: string) => void
}) {
  const hintId = useId()

  return (
    <div>
      <label className="block">
        <span className="text-sm font-medium text-ink-1">{label}</span>
        <input
          type="text"
          inputMode={inputMode}
          value={value}
          aria-describedby={hintId}
          onChange={(event) => onChange(event.target.value)}
          className={clsx(
            'mt-1.5 w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1',
            'focus:border-primary focus:outline-none',
          )}
        />
      </label>
      <span id={hintId} className="mt-1 block text-xs text-ink-3">
        {hint}
      </span>
    </div>
  )
}
