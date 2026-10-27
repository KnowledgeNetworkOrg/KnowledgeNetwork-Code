import { request } from './http'

export interface ForgeSignIn {
  login: string
}

export const fetchSignedInLogin = (signal?: AbortSignal) =>
  request<ForgeSignIn>('/api/forge/sign-in', { signal })
