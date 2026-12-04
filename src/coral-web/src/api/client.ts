import createClient, { type Middleware } from 'openapi-fetch'
import type { components, paths } from './schema'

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

/** An API failure, carrying the server's ApiError message when there is one. */
export class APIError extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

let onUnauthorized: (() => void) | null = null
export function setUnauthorizedHandler(fn: () => void) {
  onUnauthorized = fn
}

/** The web client signs in with a cookie, so every call is same-origin (/api is proxied in development). */
const errors: Middleware = {
  async onResponse({ response, schemaPath }) {
    if (response.ok) return undefined
    if (response.status === 401 && !schemaPath.startsWith('/api/Auth/')) onUnauthorized?.()
    let message = `The server answered with an error (${response.status}).`
    try {
      const body = (await response.clone().json()) as { error?: string; message?: string }
      message = body.error ?? body.message ?? message
    } catch {
      // not JSON
    }
    throw new APIError(response.status, message)
  },
}

export const api = createClient<paths>({ baseUrl: '', credentials: 'include' })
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
