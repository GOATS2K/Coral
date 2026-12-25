import createClient, { type Middleware } from 'openapi-fetch'
import type { components, paths } from './schema'
import { setOffline, unreachable } from '../state/net'

export type Schemas = components['schemas']
export type Album = Schemas['AlbumDto']
export type SimpleAlbum = Schemas['SimpleAlbumDto']
export type Artist = Schemas['ArtistDto']
export type SimpleArtist = Schemas['SimpleArtistDto']
export type Track = Schemas['SimpleTrackDto'] | Schemas['TrackDto']
export type Artwork = Schemas['ArtworkDto']
export type PlaylistSummary = Schemas['PlaylistSummaryDto']
export type Playlist = Schemas['PlaylistDto']
export type User = Schemas['UserDto']

/** An API failure, carrying the server's ApiError message when there is one, and its data. */
export class APIError extends Error {
  readonly status: number
  readonly data: unknown
  constructor(status: number, message: string, data?: unknown) {
    super(message)
    this.status = status
    this.data = data
  }
}

/** The message of a request that never reached the server (status 0). */
export const unreachableMessage = 'Couldn’t reach the server.'

let onUnauthorized: (() => void) | null = null
export function setUnauthorizedHandler(fn: () => void) {
  onUnauthorized = fn
}

/**
 * Counts the sign-ins. A 401 for a request sent before the newest one is about the old session, so it doesn't sign
 * the new one out (a slow server can answer minutes later).
 */
let session = 0
const sentIn = new WeakMap<Request, number>()
export function newSession() {
  session++
}

/** The web client signs in with a cookie, so every call is same-origin (/api is proxied in development). */
const errors: Middleware = {
  onRequest({ request }) {
    sentIn.set(request, session)
  },
  async onResponse({ request, response, schemaPath }) {
    setOffline(unreachable(response.status))
    if (unreachable(response.status)) throw new APIError(0, unreachableMessage)
    if (response.ok) return undefined
    if (response.status === 401 && !schemaPath.startsWith('/api/Auth/') && sentIn.get(request) === session) onUnauthorized?.()
    let message = `The server answered with an error (${response.status}).`
    let data: unknown
    try {
      const body = (await response.clone().json()) as { error?: string; message?: string; data?: unknown }
      message = body.error ?? body.message ?? message
      data = body.data
    } catch {
      // not JSON
    }
    throw new APIError(response.status, message, data)
  },
}

/** A request that never reached the server (network down, server stopped) marks the app offline. */
async function coralFetch(input: Request) {
  try {
    return await fetch(input)
  } catch (e) {
    if (input.signal.aborted) throw e
    setOffline(true)
    throw new APIError(0, unreachableMessage)
  }
}

export const api = createClient<paths>({ baseUrl: '', credentials: 'include', fetch: coralFetch })
api.use(errors)

/** Unwraps an openapi-fetch result; errors were already thrown by the middleware. */
export async function get<R extends { data?: unknown }>(call: Promise<R>): Promise<NonNullable<R['data']>> {
  const { data } = await call
  return data as NonNullable<R['data']>
}

/** Artwork links come back relative (/api/artwork/...). */
export function art(a: Artwork | null | undefined, size: 'small' | 'medium' | 'original' = 'medium') {
  return a?.[size] || undefined
}
