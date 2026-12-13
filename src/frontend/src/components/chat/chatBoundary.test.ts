import { readdirSync, readFileSync } from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

const here = path.resolve(fileURLToPath(new URL('.', import.meta.url)))
const src = path.resolve(here, '..', '..')
const dsComponents = path.resolve(src, 'ds', 'components')

const chatFile = (name: string) => path.join(here, name)
const otherFile = (name: string) => path.resolve(src, name)

const allowedFiles = new Set([
  otherFile('hooks/useChat.ts'),
  otherFile('api/chats.ts'),
  otherFile('api/chatEffort.ts'),
  otherFile('api/http.ts'),
  otherFile('components/spending.ts'),
  otherFile('components/howLongAgo.ts'),
])

const allowedPackages = new Set(['react', 'react-router-dom', 'lucide-react'])

const isTest = (name: string) => name.endsWith('.test.ts') || name.endsWith('.test.tsx')

const chatFiles = () =>
  readdirSync(here)
    .filter((name) => (name.endsWith('.ts') || name.endsWith('.tsx')) && !isTest(name))
    .map(chatFile)

const sources = () => [
  ...chatFiles(),
  otherFile('hooks/useChat.ts'),
  otherFile('api/chats.ts'),
]

const importSpecifiers = (source: string) => {
  const found: string[] = []
  const pattern =
    /(?:^|\n)\s*(?:import|export)\s+(?:[^'"]*?\s+from\s+)?['"]([^'"]+)['"]/g

  for (const match of source.matchAll(pattern)) found.push(match[1])

  return found
}

const inside = (target: string, folder: string) =>
  target === folder || target.startsWith(folder + path.sep)

const resolvesToAllowed = (file: string, specifier: string) => {
  const base = path.resolve(path.dirname(file), specifier)
  const candidates = [base, `${base}.ts`, `${base}.tsx`, path.join(base, 'index.ts'), path.join(base, 'index.tsx')]

  return candidates.some(
    (candidate) =>
      allowedFiles.has(candidate) || inside(candidate, here) || inside(candidate, dsComponents),
  )
}

describe('chat files', () => {
  it('Always_ImportNothingOfRunsOrTheBoard', () => {
    for (const file of sources()) {
      const source = readFileSync(file, 'utf8')

      for (const specifier of importSpecifiers(source)) {
        if (specifier.startsWith('.')) {
          expect(resolvesToAllowed(file, specifier), `${file} imports ${specifier}`).toBe(true)
        } else {
          expect(allowedPackages.has(specifier), `${file} imports ${specifier}`).toBe(true)
        }
      }
    }
  })

  it('Always_NameNoCardOrRun', () => {
    for (const file of sources()) {
      const source = readFileSync(file, 'utf8')

      expect(source, file).not.toContain('repository')
      expect(source, file).not.toContain('cardNumber')
      expect(source, file).not.toContain("'card'")
      expect(source, file).not.toContain('sessionName')
      expect(source, file).not.toContain('setInterval')
      expect(source, file).not.toContain('setTimeout')
    }
  })
})
