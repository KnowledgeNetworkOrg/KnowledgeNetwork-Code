import { useEffect, useState } from 'react'
import { Copy } from 'lucide-react'
import {
  authorizationHeader,
  makeMcpCaller,
  readMcpCallers,
  withdrawMcpCaller,
  type McpCaller,
} from '../api/mcpCallers'
import { reasonOf } from '../api/http'
import { Field, SECONDARY_BUTTON, Section } from './SettingsControls'

export function McpCallersSection() {
  const [address, setAddress] = useState<string | null>(null)
  const [callers, setCallers] = useState<McpCaller[]>([])
  const [name, setName] = useState('')
  const [made, setMade] = useState<{ caller: McpCaller; secret: string } | null>(null)
  const [makeProblem, setMakeProblem] = useState<string | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const [copyProblem, setCopyProblem] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const controller = new AbortController()

    readMcpCallers(controller.signal)
      .then((read) => {
        if (controller.signal.aborted) return
        setAddress(read.address)
        setCallers(read.callers)
      })
      .catch((caught) => {
        if (!controller.signal.aborted) setProblem(reasonOf(caught))
      })

    return () => controller.abort()
  }, [])

  const make = async () => {
    setMakeProblem(null)
    setProblem(null)
    setBusy(true)

    try {
      const answer = await makeMcpCaller(name)
      const caller = { id: answer.id, name: answer.name, madeAt: answer.madeAt }

      setName('')
      setCallers((current) => [...current, caller])
      setMade({ caller, secret: answer.secret })
      setCopyProblem(null)
    } catch (caught) {
      setMakeProblem(reasonOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const withdraw = async (caller: McpCaller) => {
    setProblem(null)
    setBusy(true)

    try {
      await withdrawMcpCaller(caller.id)
      setCallers((current) => current.filter((one) => one.id !== caller.id))
    } catch (caught) {
      setProblem(reasonOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const copy = async (text: string) => {
    setCopyProblem(null)

    try {
      await navigator.clipboard.writeText(text)
    } catch {
      setCopyProblem('The text could not be copied. Select it and copy it by hand.')
    }
  }

  return (
    <Section
      title="AI applications"
      blurb="An AI application you run yourself can ask this tool questions through its MCP server. Give each one a secret of its own."
    >
      {problem && (
        <p role="alert" className="text-sm text-danger">
          {problem}
        </p>
      )}

      <div>
        <span className="text-sm font-medium text-ink-1">MCP server address</span>
        <p className="mt-1.5 rounded-lg border border-rule bg-raised px-3 py-2 font-mono text-sm break-all text-ink-1">
          {address ?? 'The address is not known yet.'}
        </p>
      </div>

      <div>
        {callers.length === 0 ? (
          <p className="text-sm text-ink-3">No AI application has a secret yet.</p>
        ) : (
          <ul className="flex flex-col gap-2">
            {callers.map((caller) => (
              <li
                key={caller.id}
                className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-rule bg-raised px-3 py-2"
              >
                <span className="text-sm text-ink-1">
                  <span className="font-medium">{caller.name}</span>
                  <span className="mt-0.5 block text-xs text-ink-3">
                    Made {new Date(caller.madeAt).toLocaleString()}
                  </span>
                </span>
                <button
                  type="button"
                  aria-label={`Withdraw ${caller.name}`}
                  disabled={busy}
                  onClick={() => void withdraw(caller)}
                  className={SECONDARY_BUTTON}
                >
                  Withdraw
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>

      {made && (
        <div className="flex flex-col gap-3 rounded-lg border border-rule bg-raised p-3">
          <div>
            <span className="text-sm font-medium text-ink-1">Secret</span>
            <div className="mt-1.5 flex flex-wrap items-center gap-2">
              <code className="rounded bg-sunken px-2 py-1 font-mono text-sm break-all text-ink-1">
                {made.secret}
              </code>
              <button
                type="button"
                aria-label="Copy secret"
                onClick={() => void copy(made.secret)}
                className={SECONDARY_BUTTON}
              >
                <Copy size={16} />
                Copy
              </button>
            </div>
          </div>

          <div>
            <span className="text-sm font-medium text-ink-1">Header line</span>
            <div className="mt-1.5 flex flex-wrap items-center gap-2">
              <code className="rounded bg-sunken px-2 py-1 font-mono text-sm break-all text-ink-1">
                {authorizationHeader(made.secret)}
              </code>
              <button
                type="button"
                aria-label="Copy header line"
                onClick={() => void copy(authorizationHeader(made.secret))}
                className={SECONDARY_BUTTON}
              >
                <Copy size={16} />
                Copy
              </button>
            </div>
          </div>

          <p className="text-xs leading-relaxed text-ink-2">
            This secret is shown once. Copy it into the application's settings for this MCP server
            now; the tool keeps only a fingerprint and cannot show it again.
          </p>

          {copyProblem && (
            <p role="alert" className="text-xs leading-relaxed text-danger">
              {copyProblem}
            </p>
          )}
        </div>
      )}

      <div className="flex flex-col gap-2">
        <Field
          label="AI application name"
          hint="What you call this AI application."
          value={name}
          onChange={setName}
        />

        {makeProblem && <p className="text-xs leading-relaxed text-danger">{makeProblem}</p>}

        <button
          type="button"
          disabled={busy}
          onClick={() => void make()}
          className="flex items-center gap-2 self-start rounded-lg bg-primary px-4 py-2 text-sm font-medium text-ink-inverse transition-colors hover:bg-primary-ink disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
        >
          Make a secret
        </button>
      </div>
    </Section>
  )
}
