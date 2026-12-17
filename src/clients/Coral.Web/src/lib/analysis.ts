import { getDefaultStore } from 'jotai'
import { api, APIError, get, type Artwork, type SimpleAlbum, type Track } from '../api/client'
import { userAtom } from '../state/atoms'
import { offlineAtom } from '../state/net'
import { showToast } from '../state/toast'

/** "Analyse again": key, BPM and mood for one track or a whole album. A key or BPM from a tag stays. */

/** The server analyses tracks from 1 to 15 minutes long. */
const minSeconds = 60
const maxSeconds = 15 * 60

/** Admins, online: offline the request can't reach the server. */
const canRequest = () => {
  const store = getDefaultStore()
  return store.get(userAtom)?.role === 'Admin' && !store.get(offlineAtom)
}

/** Admins online only, and only for a track the server analyses. */
export const canAnalyseTrack = (t: Track) =>
  canRequest() && t.durationInSeconds >= minSeconds && t.durationInSeconds <= maxSeconds

export const canAnalyseAlbum = () => canRequest()

/** An album's toast: "Analysing 12 tracks." The new values show the next time a list loads. */
const albumText = (count: number) =>
  count === 0 ? 'No tracks to analyse.' : `Analysing ${count} ${count === 1 ? 'track' : 'tracks'}.`

async function request(load: () => Promise<{ tracks: number }>, text: (count: number) => string, artwork?: Artwork | null) {
  try {
    const { tracks } = await load()
    showToast({ text: text(tracks), artwork })
  } catch (e) {
    console.warn('[analysis] analyse again', e)
    if (e instanceof APIError && e.status !== 0) showToast({ text: e.message, artwork })
  }
}

export const analyseTrack = (t: Track, artwork?: Artwork | null) =>
  request(() => get(api.POST('/api/tracks/{trackId}/analyse', { params: { path: { trackId: t.id } } })), () => 'Analysing this track.', artwork)

export const analyseAlbum = (a: SimpleAlbum) =>
  request(() => get(api.POST('/api/albums/{albumId}/analyse', { params: { path: { albumId: a.id } } })), albumText, a.artworks)
