import { useEffect, useState } from 'react'
import { fetchSignedInLogin } from '../api/forge'

/** The login this computer is signed in to GitHub as, read once. Null while unknown or unreadable. */
export function useSignedInLogin() {
  const [login, setLogin] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()

    fetchSignedInLogin(controller.signal)
      .then((answer) => {
        if (!controller.signal.aborted) setLogin(answer.login)
      })
      .catch(() => {
        // An unreadable login still asks before a held card is taken, so every holder counts.
      })

    return () => controller.abort()
  }, [])

  return login
}
