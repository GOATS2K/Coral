import { atom } from 'jotai'
import { api, get, type Schemas, type SimpleAlbum } from '../api/client'
import { keys, queryClient } from '../api/queries'
import { copyText } from '../lib/copyText'
import { useServer } from '../lib/hooks'
import { showToast } from './toast'

/** A link that works, for admins. */
export type SharedLink = Schemas['SharedLinkDto']
/** What someone with a link gets. */
export type SharedAlbum = Schemas['SharedAlbumDto']
export type ShareSettings = Pick<SharedLink, 'downloads' | 'days'>

/** The album whose Share dialog is open. */
export const sharingAtom = atom<SimpleAlbum | null>(null)

/** The links that work now, the newest first. Admins only. */
export const useSharedLinks = (enabled = true) => useServer(keys.sharedLinks, () => get(api.GET('/api/shared-links')), { enabled })

const linksChanged = () => queryClient.invalidateQueries({ queryKey: keys.sharedLinks })

const urlOf = (link: SharedLink) => `${location.origin}/share/${link.token}`

const copied = (album: SimpleAlbum) => showToast({ text: 'Link copied', artwork: album.artworks })

/** Makes the album's link. Call it in the click: the copy starts before the server's answer (see copyText). */
export async function createAndCopy(album: SimpleAlbum, settings: ShareSettings, failed: (message: string) => void) {
  const made = get(api.POST('/api/shared-links', { body: { albumId: album.id, ...settings } }))
  const copy = copyText(made.then(urlOf)).then(() => true, (e: unknown) => { console.warn('[share] copy', e); return false })
  try {
    await made
  } catch (e) {
    console.warn('[share] create', e)
    failed('Couldn’t save the link.')
    return false
  }
  void linksChanged()
  if (!await copy) {
    failed('Couldn’t copy the link.')
    return false
  }
  copied(album)
  return true
}

/** False when the browser refused. `failed` shows why. */
export async function copyLink(link: SharedLink, failed = (text: string) => showToast({ text })) {
  try {
    await copyText(urlOf(link))
  } catch (e) {
    console.warn('[share] copy', e)
    failed('Couldn’t copy the link.')
    return false
  }
  copied(link.album)
  return true
}

/** A link that is out there follows each change at once. */
export async function changeLink(link: SharedLink, settings: ShareSettings) {
  await get(api.PUT('/api/shared-links/{id}', { params: { path: { id: link.id } }, body: settings }))
  await linksChanged()
}

/** Undo brings the same link back. */
export async function disableLink(link: SharedLink) {
  const params = { path: { id: link.id } }
  try {
    await api.DELETE('/api/shared-links/{id}', { params })
  } catch (e) {
    console.warn('[share] disable', e)
    showToast({ text: 'Couldn’t disable the link.' })
    return
  }
  void linksChanged()
  const undo = async () => {
    try {
      await api.POST('/api/shared-links/{id}/restore', { params })
    } catch (e) {
      console.warn('[share] restore', e)
      showToast({ text: 'Couldn’t enable the link.' })
    }
    void linksChanged()
  }
  showToast({ text: 'Link disabled', artwork: link.album.artworks, undo: () => void undo() })
}
