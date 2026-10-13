import { useEffect, useState } from 'react'

/** A clock that ticks every second while `on`, so elapsed and quiet time can be drawn. */
export function useNow(on: boolean) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!on) return
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(t)
  }, [on])
  return now
}
